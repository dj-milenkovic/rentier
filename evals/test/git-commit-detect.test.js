'use strict';
// .claude/hooks/lib/git-commit-detect.ps1 and the three commit gates that share it.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync, spawnSync } = require('node:child_process');
const { REPO_ROOT } = require('../lib/paths');
const { resolveExecutable } = require('../lib/exec');

const HOOKS = path.join(REPO_ROOT, '.claude', 'hooks');
const GATES = ['format-gate', 'comment-gate', 'eval-gate'];

const RUNS_COMMIT = [
  'git commit -m "x"',
  'git commit',
  'git add -A && git commit -m "x"',
  'git -C C:\\repo commit -m "x"',
  'git -C "C:\\my repo" commit -m "x"',
  'git -c user.name=a commit -m "x"',
  'git -c user.name="A B" commit -m x',
  'git --git-dir .git commit -m x',
  'git commit --amend --no-edit',
  "git commit -F - <<'EOF'\nsubject\n\nit's a \"body\nEOF",
  'cd src; git commit -m "x"',
  'cd src\ngit commit -m "x"',
  'cd src\r\ngit commit -m "x"',
  'git \\\n  commit -m x',
  'git commit -m "$(cat <<\'EOF\'\nmsg; don\'t "stop"\nEOF\n)"',
  '(cd src && git commit -m x)',
  'if git diff --quiet; then git commit -m x; fi',
  'GIT_AUTHOR_NAME="A B" git commit -m x',
  'env A=b git commit -m x',
  'sudo -u me git commit -m x',
  'timeout 60 git commit -m x',
  '/usr/bin/git commit -m x',
  '"git" commit -m x',
  'echo "$(git commit -m x)"',
  'echo `git commit -m x`',
  'bash -c "git commit -m x"',
  "env A=b bash -lc 'cd src && git commit -m x'",
  'eval "git commit -m x"',
  "bash <<'EOF'\ngit commit -m x\nEOF",
  'echo "git commit -m x" | bash',
  'cat <<EOF\n$(git commit -m x)\nEOF',
  "ls # don't stop here\ngit commit -m x",
  'cat <<EOF > notes.txt\nhello\nEOF\ngit commit -m x',
  'echo "unclosed && git commit -m x',
  "git add -A; if ($?) { git commit -m 'x' }",
  "git commit -m @'\nit's a subject\n'@",
  '& git commit -m "a `"quoted`" word"',
];

const ONLY_MENTIONS_COMMIT = [
  'git stash list',
  'git status',
  'git log --oneline',
  'git diff --cached',
  'git commit-tree HEAD^{tree}',
  'echo "run git commit later"',
  "Write-Output 'git commit'",
  'echo git commit',
  'Get-Content p.json | pwsh -File .claude/hooks/comment-gate.ps1',
  `echo '{"tool_input":{"command":"git commit -m x"}}' | pwsh -NoProfile -File .claude/hooks/comment-gate.ps1`,
  "pwsh -File .claude/hooks/comment-gate.ps1 <<'EOF'\n{\"command\":\"git commit -m x\"}\nEOF",
  'git checkout -b topic',
  'git restore --staged x',
  'grep -rn "git commit" docs/',
  'grep -rn git docs/ | grep commit',
  'git log --grep "git commit"',
  'git stash list; echo "before git commit"',
  'gh pr create --body "This PR explains how to git commit"',
  "gh pr create --body \"$(cat <<'EOF'\nIt's blocked:\ngit commit -m x\nEOF\n)\"",
  "cat <<'EOF' > notes.md\nrun `git commit` and\ngit commit -m x\nEOF",
  'ls # then git commit -m x',
  'find docs -name "git commit*"',
];

/** Runs the helper once over all commands (one pwsh start instead of one per command). */
function detect(commands) {
  const script = `. '${path.join(HOOKS, 'lib', 'git-commit-detect.ps1').replaceAll("'", "''")}'
    $commands = [Console]::In.ReadToEnd() | ConvertFrom-Json
    ConvertTo-Json -Compress @($commands | ForEach-Object { [bool](Test-GitCommitCommand $_) })`;
  const out = execFileSync(resolveExecutable('pwsh'), ['-NoProfile', '-NonInteractive', '-Command', script], {
    input: JSON.stringify(commands),
    encoding: 'utf8',
  });
  return JSON.parse(out);
}

const mismatches = (commands, expected) => {
  const actual = detect(commands);
  assert.equal(actual.length, commands.length);
  return commands.filter((_c, i) => actual[i] !== expected);
};

test('testGitCommitCommand_CommandRunsCommit_True', () => {
  assert.deepEqual(mismatches(RUNS_COMMIT, true), []);
});

test('testGitCommitCommand_CommandOnlyMentionsCommit_False', () => {
  assert.deepEqual(mismatches(ONLY_MENTIONS_COMMIT, false), []);
});

test('testGitCommitCommand_LongMessage_StaysFast', () => {
  const started = Date.now();
const longCommit = `git commit -F - <<'EOF'\n${"it's a line\n".repeat(2000)}EOF`;
  const longMention = `gh pr create --body "${'git commit '.repeat(3000)}"`;
  assert.deepEqual(detect([longCommit, longMention]), [true, false]);
  assert.ok(Date.now() - started < 10000);
});

/**
 * A project folder in which every gate that gets past detection says so on stderr: format-gate
 * and comment-gate miss their solution/tool, eval-gate finds a check that reports a stale stamp.
 */
function stubProject() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-gates-'));
  fs.mkdirSync(path.join(root, 'evals', 'scripts'), { recursive: true });
  fs.mkdirSync(path.join(root, 'evals', 'node_modules', 'yaml'), { recursive: true });
  fs.writeFileSync(path.join(root, 'evals', 'scripts', 'check-stamps.js'), 'console.error("stale");process.exit(1);');
  return root;
}

function runGate(gate, command, root) {
  return spawnSync(resolveExecutable('pwsh'), ['-NoProfile', '-NonInteractive', '-File', path.join(HOOKS, `${gate}.ps1`)], {
    input: JSON.stringify({ cwd: root, tool_input: { command } }),
    env: { ...process.env, CLAUDE_PROJECT_DIR: root },
    encoding: 'utf8',
  });
}

for (const gate of GATES) {
  test(`${gate}_OnlyActsOnCommandsThatRunCommit`, () => {
    const root = stubProject();
    const acted = runGate(gate, 'git add -A && git commit -m "x"', root);
    assert.match(acted.stderr, new RegExp(`^${gate}`));
    assert.equal(acted.status, gate === 'eval-gate' ? 2 : 0);

    const ignored = runGate(gate, 'git stash list; echo "before git commit"', root);
    assert.deepEqual([ignored.status, ignored.stderr], [0, '']);
  });
}

test('evalGate_CheckScriptMissing_AllowsButWarns', () => {
  const r = runGate('eval-gate', 'git commit -m x', fs.mkdtempSync(path.join(os.tmpdir(), 'evals-gates-')));
  assert.equal(r.status, 0);
  assert.match(r.stderr, /^eval-gate skipped/);
});

test('projectHooks_EveryScript_ResolvesFromAnyDirectory', () => {
  const settings = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, '.claude', 'settings.json'), 'utf8'));
  const scripts = Object.values(settings.hooks).flat().flatMap((m) => m.hooks).filter((h) => h.command.startsWith('pwsh'));
  assert.ok(scripts.length > 0);
  for (const hook of scripts) {
    const file = hook.args?.at(-1) ?? hook.command;
    assert.match(file, /^\$\{CLAUDE_PROJECT_DIR\}\//);
    assert.ok(fs.existsSync(file.replace('${CLAUDE_PROJECT_DIR}', REPO_ROOT)), file);
  }
});

test('commitGates_BothShellTools_AreMatched', () => {
  const settings = JSON.parse(fs.readFileSync(path.join(REPO_ROOT, '.claude', 'settings.json'), 'utf8'));
  const matchersOf = (gate) => settings.hooks.PreToolUse.filter((m) => JSON.stringify(m.hooks).includes(gate)).map((m) => m.matcher);
  for (const gate of GATES) assert.deepEqual(matchersOf(gate), ['Bash|PowerShell']);
});

test('evalGate_EvalSkipInQuotedMessage_Allowed', () => {
  const r = runGate('eval-gate', 'git commit -m "x\n\nEval-Skip: reason"', stubProject());
  assert.deepEqual([r.status, r.stderr], [0, '']);
});
