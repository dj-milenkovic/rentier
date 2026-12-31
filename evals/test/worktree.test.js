'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { missingCommits, createWorktree, removeWorktree, removeLeftovers, tempName, changedFiles } = require('../lib/worktree');
const { worktreeSnapshot } = require('../lib/snapshot');

const HOLDOUT = 'evals/cases/other/holdout/tests/HiddenTests.cs';
const SKILL = '.claude/skills/secret/SKILL.md';

function sourceRepo() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-source-'));
  const git = (...args) => execFileSync('git', ['-c', 'user.name=t', '-c', 'user.email=t@t', ...args], { cwd: root, encoding: 'utf8' }).trim();
  fs.mkdirSync(path.dirname(path.join(root, SKILL)), { recursive: true });
  fs.writeFileSync(path.join(root, SKILL), 'the fact under test');
  fs.writeFileSync(path.join(root, 'CLAUDE.md'), '# x');
  fs.writeFileSync(path.join(root, 'code.txt'), 'code');
  fs.mkdirSync(path.dirname(path.join(root, HOLDOUT)), { recursive: true });
  fs.writeFileSync(path.join(root, HOLDOUT), 'hidden');
  git('init', '-q');
  git('add', '-A');
  git('commit', '-q', '-m', 'base');
  return { root, commit: git('rev-parse', 'HEAD') };
}

function withWorktree(opts, check) {
  const { root, commit } = sourceRepo();
  const worktree = createWorktree({ commit, inputs: worktreeSnapshot(root), label: 'test', repoRoot: root, ...opts });
  try {
    check(worktree, (...args) => execFileSync('git', args, { cwd: worktree, encoding: 'utf8' }).trim());
  } finally {
    removeWorktree(worktree, root);
  }
}

test('createWorktree_HideHistory_RemovedAssetIsNotInHistory', () => {
  withWorktree({ removeAssets: ['skill:secret'], hideHistory: true }, (worktree, git) => {
    assert.equal(fs.existsSync(path.join(worktree, SKILL)), false);
    assert.equal(git('log', '--all', '--format=%H', '--', SKILL), '');
    assert.equal(git('rev-list', '--count', '--all'), '1');
    assert.equal(fs.readFileSync(path.join(worktree, 'code.txt'), 'utf8'), 'code');
    assert.deepEqual(changedFiles(worktree), []);
  });
});

test('createWorktree_Default_KeepsFixtureHistory', () => {
  withWorktree({}, (_worktree, git) => assert.equal(git('rev-list', '--count', 'HEAD'), '2'));
});

test('createWorktree_FixtureHoldsEvals_SessionStartsWithoutThem', () => {
  for (const hideHistory of [false, true]) {
    withWorktree({ hideHistory }, (worktree, git) => {
      assert.equal(fs.existsSync(path.join(worktree, 'evals')), false);
      assert.deepEqual(changedFiles(worktree), [], 'the removal must not look like an edit by the agent');
      if (hideHistory) assert.equal(git('log', '--all', '--format=%H', '--', HOLDOUT), '');
    });
  }
});

test('removeLeftovers_DeadOwnerOrDayOld_RemovedWhileLiveAndKeptStay', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-leftovers-'));
  const dead = execFileSync(process.execPath, ['-p', 'process.pid'], { encoding: 'utf8' }).trim();
  const old = 'tax-code-refactor-calcul-efeabc';
  const names = [`a-${dead}-abcdef`, old, 'b-notes', tempName('live'), `keep-c-${dead}-abcdef`];
  for (const name of names) fs.mkdirSync(path.join(root, name));
  const twoDaysAgo = new Date(Date.now() - 2 * 24 * 60 * 60 * 1000);
  fs.utimesSync(path.join(root, old), twoDaysAgo, twoDaysAgo);

  assert.deepEqual(removeLeftovers(root, sourceRepo().root).sort(), [names[0], old].sort());
  assert.deepEqual(fs.readdirSync(root).sort(), [names[2], names[3], names[4]].sort());
});

test('missingCommits_UnknownCommit_ReportedOnce', () => {
  const { root, commit } = sourceRepo();
  const unknown = 'b'.repeat(40);
  assert.deepEqual(missingCommits([commit, unknown, unknown], root), [unknown]);
});
