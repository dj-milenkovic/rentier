'use strict';
// Run the real Claude Code CLI headless, isolated from the user's own setup.
//
// Isolation (the gate must measure the repo's assets, not ~/.claude):
//   --setting-sources project,local   user settings, user plugins, user skills are not loaded
//   --strict-mcp-config + empty file  no MCP servers at all
//   --no-session-persistence          nothing written to ~/.claude/projects
//   CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 + autoMemoryEnabled:false   no auto-memory
// Permissions: a strict allowlist in a --settings file (merged with the project's own
// settings.json), and --permission-prompts none so anything else is denied, not asked.
// The same --settings file injects the InstructionsLoaded logger (lib/hooks/log-instructions.js)
// because stream-json does not show which CLAUDE.md / rules were loaded.
//
// The prompt goes in on stdin, so no case text ever passes through a shell command line.

const fs = require('node:fs');
const path = require('node:path');
const { spawn, execFileSync } = require('node:child_process');
const { parseTrace } = require('./trace');
const { NO_BUILD_SERVERS, killTree, resolveExecutable } = require('./exec');

const BASE_ALLOW = [
  'Read',
  'Edit',
  'Write',
  'Grep',
  'Glob',
  'Skill',
  'Task',
  'Agent',
  'Bash(dotnet build*)',
  'Bash(dotnet test*)',
  'Bash(dotnet format*)',
  'PowerShell(dotnet build*)',
  'PowerShell(dotnet test*)',
  'PowerShell(dotnet format*)',
];

// Deny beats allow in every settings source, so these hold even though the project's
// settings.json allows some read-only gh/git commands.
const DENY = [
  'WebFetch',
  'WebSearch',
  'Bash(gh *)',
  'Bash(git push*)',
  'Bash(curl *)',
  'Bash(wget *)',
  'PowerShell(gh *)',
  'PowerShell(git push*)',
  'PowerShell(Invoke-WebRequest*)',
  'PowerShell(Invoke-RestMethod*)',
];

const EARLY_STOP_POLL_MS = 1000;

const HOOK_SCRIPT = path.resolve(__dirname, 'hooks', 'log-instructions.js');

function buildSettings(extraAllow = []) {
  const nodeCmd = `node "${HOOK_SCRIPT.split(path.sep).join('/')}"`;
  return {
    autoMemoryEnabled: false,
    permissions: { allow: [...BASE_ALLOW, ...extraAllow], deny: DENY },
    hooks: {
      InstructionsLoaded: [{ hooks: [{ type: 'command', command: nodeCmd, timeout: 10 }] }],
    },
  };
}

function buildArgs({ model, settingsFile, mcpFile, runAs = null }) {
  return [
    '-p',
    '--output-format',
    'stream-json',
    '--verbose',
    '--model',
    model,
    '--setting-sources',
    'project,local',
    '--settings',
    settingsFile,
    '--strict-mcp-config',
    '--mcp-config',
    mcpFile,
    '--no-session-persistence',
    '--permission-prompts',
    'none',
    ...(runAs ? ['--agent', runAs] : []),
  ];
}

/** The claude executable. On Windows the npm shim is a .cmd; resolve the real .exe behind it. */
function resolveClaude() {
  if (process.env.EVALS_CLAUDE_BIN) return process.env.EVALS_CLAUDE_BIN;
  if (process.platform !== 'win32') return resolveExecutable('claude');
  try {
    const hits = execFileSync(resolveExecutable('where'), ['claude'], { encoding: 'utf8' }).split(/\r?\n/).filter(Boolean);
    const exe = hits.find((h) => h.toLowerCase().endsWith('.exe'));
    if (exe) return exe;
    const cmd = hits.find((h) => h.toLowerCase().endsWith('.cmd'));
    if (cmd) {
      const candidate = path.join(path.dirname(cmd), 'node_modules', '@anthropic-ai', 'claude-code', 'bin', 'claude.exe');
      if (fs.existsSync(candidate)) return candidate;
    }
  } catch {
    // fall through
  }
  throw new Error('Could not find the claude executable (set EVALS_CLAUDE_BIN to its full path)');
}

/**
 * Run one headless session in `cwd`.
 * @param {string|null} opts.runAs  agent to run the main session as (`claude --agent`); `model` still applies
 * @param {((trace: object) => boolean)|null} opts.stopWhen  end the session as soon as this holds, to save usage
 * @returns {Promise<{ trace, stdout, stderr, exitCode, timedOut, stoppedEarly, durationMs, infraError: string|null }>}
 */
function runClaude({ cwd, prompt, model, timeoutSec, extraAllow = [], workDir, runAs = null, stopWhen = null }) {
  fs.mkdirSync(workDir, { recursive: true });
  const settingsFile = path.join(workDir, 'settings.json');
  const mcpFile = path.join(workDir, 'mcp.json');
  const instructionsLog = path.join(workDir, 'instructions.jsonl');
  fs.writeFileSync(settingsFile, JSON.stringify(buildSettings(extraAllow), null, 2));
  fs.writeFileSync(mcpFile, JSON.stringify({ mcpServers: {} }));
  fs.rmSync(instructionsLog, { force: true });

  const started = Date.now();
  return new Promise((resolve) => {
    const child = spawn(resolveClaude(), buildArgs({ model, settingsFile, mcpFile, runAs }), {
      cwd,
      env: {
        ...process.env,
        ...NO_BUILD_SERVERS,
        CLAUDE_CODE_DISABLE_AUTO_MEMORY: '1',
        EVALS_INSTRUCTIONS_LOG: instructionsLog,
      },
      stdio: ['pipe', 'pipe', 'pipe'],
      windowsHide: true,
    });
    let stdout = '';
    let stderr = '';
    let timedOut = false;
    let stoppedEarly = false;
    const readInstructions = () => (fs.existsSync(instructionsLog) ? fs.readFileSync(instructionsLog, 'utf8') : '');
    child.stdout.setEncoding('utf8').on('data', (d) => (stdout += d));
    child.stderr.setEncoding('utf8').on('data', (d) => (stderr += d));
    const timer = setTimeout(() => {
      timedOut = true;
      killTree(child);
    }, timeoutSec * 1000);
    const poll = setInterval(() => {
      if (!stopWhen || stoppedEarly) return;
      const soFar = parseTrace(stdout, readInstructions(), cwd);
      if (soFar.result || !soFar.claudeMdLoaded || !stopWhen(soFar)) return;
      stoppedEarly = true;
      killTree(child);
    }, EARLY_STOP_POLL_MS);

    const finish = (exitCode, spawnError) => {
      clearTimeout(timer);
      clearInterval(poll);
      fs.writeFileSync(path.join(workDir, 'stream.jsonl'), stdout);
      fs.writeFileSync(path.join(workDir, 'stderr.txt'), stderr);
      const trace = parseTrace(stdout, readInstructions(), cwd);
      resolve({
        trace,
        stdout,
        stderr,
        exitCode,
        timedOut,
        stoppedEarly,
        durationMs: Date.now() - started,
        infraError: classifyInfraError({
          trace,
          exitCode,
          timedOut,
          stoppedEarly,
          timeoutSec,
          stderr,
          spawnError,
          expectClaudeMd: fs.existsSync(path.join(cwd, 'CLAUDE.md')),
        }),
      });
    };
    child.on('error', (err) => finish(null, err));
    child.on('close', (code) => finish(code, null));
    child.stdin.end(prompt);
  });
}

/**
 * Infra failures are ERRORS, not FAILS: the run says nothing about the asset, so it cannot
 * stamp it. Returns a reason string, or null when the session ran normally.
 */
function classifyInfraError({ trace, exitCode, timedOut, stoppedEarly = false, timeoutSec, stderr, spawnError, expectClaudeMd = true }) {
  if (spawnError) return `could not start claude: ${spawnError.message}`;
  if (timedOut) return `timed out after ${timeoutSec}s`;
  if (trace.rateLimited) return 'usage limit reached (rate_limit_event rejected)';
  if (!trace.sessionStarted) return `claude exited (${exitCode}) before the session started: ${String(stderr).trim().slice(-300)}`;
  if (!trace.result && !stoppedEarly) return `claude exited (${exitCode}) without a result event (crash?): ${String(stderr).trim().slice(-300)}`;
  if (trace.result?.isError) {
    const status = trace.result.apiErrorStatus ? ` (API status ${trace.result.apiErrorStatus})` : '';
    return `session ended in error: ${trace.result.subtype}${status}`;
  }
  // The InstructionsLoaded logger proves our --settings file was applied. Without it the
  // permission allowlist and isolation are unknown, so the run cannot be trusted.
  // (Skipped when the run deliberately has no CLAUDE.md, e.g. the "without" variant of a
  // claude-md lift case.)
  if (expectClaudeMd && !trace.claudeMdLoaded) {
    return 'no InstructionsLoaded event for CLAUDE.md: the eval --settings file was not applied';
  }
  return null;
}

module.exports = { runClaude, buildSettings, buildArgs, classifyInfraError, BASE_ALLOW, DENY };
