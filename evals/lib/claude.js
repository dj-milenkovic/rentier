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

function buildArgs({ model, settingsFile, mcpFile }) {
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
  ];
}

/** The claude executable. On Windows the npm shim is a .cmd; resolve the real .exe behind it. */
function resolveClaude() {
  if (process.env.EVALS_CLAUDE_BIN) return process.env.EVALS_CLAUDE_BIN;
  if (process.platform !== 'win32') return 'claude';
  try {
    const hits = execFileSync('where', ['claude'], { encoding: 'utf8' }).split(/\r?\n/).filter(Boolean);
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

function killTree(child) {
  if (!child.pid) return;
  if (process.platform === 'win32') {
    try {
      execFileSync('taskkill', ['/pid', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
    } catch {
      // already gone
    }
  } else {
    child.kill('SIGKILL');
  }
}

/**
 * Run one headless session in `cwd`.
 * @returns {Promise<{ trace, stdout, stderr, exitCode, timedOut, durationMs, infraError: string|null }>}
 */
function runClaude({ cwd, prompt, model, timeoutSec, extraAllow = [], workDir }) {
  fs.mkdirSync(workDir, { recursive: true });
  const settingsFile = path.join(workDir, 'settings.json');
  const mcpFile = path.join(workDir, 'mcp.json');
  const instructionsLog = path.join(workDir, 'instructions.jsonl');
  fs.writeFileSync(settingsFile, JSON.stringify(buildSettings(extraAllow), null, 2));
  fs.writeFileSync(mcpFile, JSON.stringify({ mcpServers: {} }));
  fs.rmSync(instructionsLog, { force: true });

  const started = Date.now();
  return new Promise((resolve) => {
    const child = spawn(resolveClaude(), buildArgs({ model, settingsFile, mcpFile }), {
      cwd,
      env: {
        ...process.env,
        CLAUDE_CODE_DISABLE_AUTO_MEMORY: '1',
        EVALS_INSTRUCTIONS_LOG: instructionsLog,
      },
      stdio: ['pipe', 'pipe', 'pipe'],
      windowsHide: true,
    });
    let stdout = '';
    let stderr = '';
    let timedOut = false;
    child.stdout.setEncoding('utf8').on('data', (d) => (stdout += d));
    child.stderr.setEncoding('utf8').on('data', (d) => (stderr += d));
    const timer = setTimeout(() => {
      timedOut = true;
      killTree(child);
    }, timeoutSec * 1000);

    const finish = (exitCode, spawnError) => {
      clearTimeout(timer);
      fs.writeFileSync(path.join(workDir, 'stream.jsonl'), stdout);
      fs.writeFileSync(path.join(workDir, 'stderr.txt'), stderr);
      const instructionsText = fs.existsSync(instructionsLog) ? fs.readFileSync(instructionsLog, 'utf8') : '';
      const trace = parseTrace(stdout, instructionsText, cwd);
      resolve({
        trace,
        stdout,
        stderr,
        exitCode,
        timedOut,
        durationMs: Date.now() - started,
        infraError: classifyInfraError({
          trace,
          exitCode,
          timedOut,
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
 * Infra failures are ERRORS, not FAILS: the run says nothing about the asset, and any error
 * blocks stamping. Returns a reason string, or null when the session ran normally.
 */
function classifyInfraError({ trace, exitCode, timedOut, timeoutSec, stderr, spawnError, expectClaudeMd = true }) {
  if (spawnError) return `could not start claude: ${spawnError.message}`;
  if (timedOut) return `timed out after ${timeoutSec}s`;
  if (trace.rateLimited) return 'usage limit reached (rate_limit_event rejected)';
  if (!trace.sessionStarted) return `claude exited (${exitCode}) before the session started: ${String(stderr).trim().slice(-300)}`;
  if (!trace.result) return `claude exited (${exitCode}) without a result event (crash?): ${String(stderr).trim().slice(-300)}`;
  if (trace.result.isError) {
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
