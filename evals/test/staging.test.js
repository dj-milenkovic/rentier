'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { parseGitOps, decideSnapshot, isEvalRelevant, stripQuoted } = require('../lib/staging');

const repoRoot = path.resolve('/repo');
const ops = (cmd, cwd = repoRoot) => parseGitOps(cmd, { cwd, repoRoot });
const clean = { evalUnstaged: [], evalUntracked: [], evalDirty: false };
const dirty = (unstaged, untracked = []) => ({ evalUnstaged: unstaged, evalUntracked: untracked, evalDirty: true });

test('parseGitOps_PlainCommit_NoOps', () => {
  assert.deepEqual(ops('git commit -m "feat: x"'), []);
  assert.deepEqual(ops('git commit -q -m "x" --no-verify'), []);
});

test('parseGitOps_MessageText_IsNotParsedAsCommands', () => {
  assert.deepEqual(ops('git commit -m "run git add -A && git rm x"'), []);
  const heredoc = "git commit -F - <<'EOF'\ngit add -A\ngit rm foo\nEOF";
  assert.deepEqual(ops(heredoc), []);
  assert.deepEqual(ops('git commit -m "$(cat <<\'EOF\'\nmsg; git add -A\nEOF\n)"'), []);
});

test('parseGitOps_PowerShellHereStringMessage_IsNotParsedAsCommands', () => {
  assert.deepEqual(ops("git commit -m @'\nit's done\ngit add -A; git rm foo\n'@"), []);
  assert.deepEqual(ops('git add -A; git commit -m @"\r\nsay "hi"\r\ngit rm foo\r\n"@'), [{ op: 'all' }]);
});

test('parseGitOps_AddAll_Forms', () => {
  assert.deepEqual(ops('git add -A && git commit -m x'), [{ op: 'all' }]);
  assert.deepEqual(ops('git add --all; git commit -m x'), [{ op: 'all' }]);
  assert.deepEqual(ops('git add . && git commit -m x'), [{ op: 'all' }]);
  assert.deepEqual(ops('git add :/ && git commit -m x'), [{ op: 'all' }]);
  assert.deepEqual(ops('git -C /repo add . && git commit -m x', path.resolve('/elsewhere')), [{ op: 'all' }]);
});

test('parseGitOps_AddDotInSubdir_IsPaths', () => {
  assert.deepEqual(ops('git add . && git commit -m x', path.join(repoRoot, 'src')), [{ op: 'paths', paths: ['src'] }]);
});

test('parseGitOps_TrackedOnly_Forms', () => {
  assert.deepEqual(ops('git commit -am "x"'), [{ op: 'tracked' }]);
  assert.deepEqual(ops('git commit -a -m x'), [{ op: 'tracked' }]);
  assert.deepEqual(ops('git commit --all -m x'), [{ op: 'tracked' }]);
  assert.deepEqual(ops('git add -u && git commit -m x'), [{ op: 'tracked' }]);
  assert.deepEqual(ops('git commit --amend -m x'), [], '--amend is not -a');
});

test('parseGitOps_Unpredictable_Forms', () => {
  assert.equal(ops('git rm CLAUDE.md && git commit -m x')[0].op, 'unknown');
  assert.equal(ops('git commit -m x CLAUDE.md')[0].op, 'unknown');
  assert.equal(ops('git commit -m x -- CLAUDE.md')[0].op, 'unknown');
  assert.equal(ops('git commit -i -m x')[0].op, 'unknown');
  assert.equal(ops('git add "*.md" && git commit -m x')[0].op, 'unknown');
  assert.equal(ops('git add .claude/*.md && git commit -m x')[0].op, 'unknown');
});

test('decideSnapshot_PlainCommit_Index', () => {
  assert.deepEqual(decideSnapshot([], dirty(['CLAUDE.md'])), { check: 'index' });
});

test('decideSnapshot_AddAll_Worktree', () => {
  assert.deepEqual(decideSnapshot([{ op: 'all' }], dirty(['CLAUDE.md'])), { check: 'worktree' });
});

test('decideSnapshot_AddUnrelatedPaths_Index', () => {
  assert.deepEqual(decideSnapshot([{ op: 'paths', paths: ['src/x.cs'] }], dirty(['.claude/skills/a/SKILL.md'])), { check: 'index' });
});

test('decideSnapshot_AddAllPendingEvalPaths_Worktree', () => {
  const d = decideSnapshot([{ op: 'paths', paths: ['CLAUDE.md', 'evals/results'] }], dirty(['CLAUDE.md', 'evals/results/stamps.json']));
  assert.deepEqual(d, { check: 'worktree' });
});

test('decideSnapshot_AddSomePendingEvalPaths_Block', () => {
  const d = decideSnapshot([{ op: 'paths', paths: ['CLAUDE.md'] }], dirty(['CLAUDE.md', 'evals/results/stamps.json']));
  assert.match(d.block, /mix staged and unstaged/);
});

test('decideSnapshot_CommitAllWithUntrackedEvalFile_Block', () => {
  assert.match(decideSnapshot([{ op: 'tracked' }], dirty(['evals/cases/new/case.yaml'], ['evals/cases/new/case.yaml'])).block, /untracked/);
  assert.deepEqual(decideSnapshot([{ op: 'tracked' }], dirty(['CLAUDE.md'])), { check: 'worktree' });
});

test('decideSnapshot_Unknown_BlockOnlyWhenEvalFilesPending', () => {
  assert.deepEqual(decideSnapshot([{ op: 'unknown', why: 'git rm' }], clean), { check: 'none' });
  assert.match(decideSnapshot([{ op: 'unknown', why: 'git rm' }], dirty(['CLAUDE.md'])).block, /cannot predict/);
});

test('isEvalRelevant_Paths', () => {
  for (const p of ['CLAUDE.md', '.claude/settings.json', '.claude/skills/x/SKILL.md', 'evals/cases/a/case.yaml', 'evals/results/stamps.json']) {
    assert.equal(isEvalRelevant(p), true, p);
  }
  for (const p of ['src/a.cs', 'docs/TESTING.md', 'evals/node_modules/x/index.js', 'evals/results/raw/latest.json']) {
    assert.equal(isEvalRelevant(p), false, p);
  }
});

test('stripQuoted_HeredocWithoutTerminator_IsLeftAlone', () => {
  assert.equal(stripQuoted('cat <<EOF\nbody\n'), 'cat <<EOF\nbody\n');
});

test('stripQuoted_IndentedTerminatorAndLaterOpener_StripsBothHeredocs', () => {
  assert.equal(stripQuoted('a <<-EOF\nx\n\tEOF\nb <<X\ny\nX'), 'a  _heredoc_ \nb  _heredoc_ ');
});

test('stripQuoted_TerminatorTextInsideLongerWord_DoesNotEndHeredoc', () => {
  assert.equal(stripQuoted('a <<EOF\nEOFX\nEOF\n'), 'a  _heredoc_ \n');
});
