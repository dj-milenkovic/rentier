#!/usr/bin/env node
'use strict';
// Are the stamps current for every eval-covered asset a commit changes?
// Used by .claude/hooks/eval-gate.ps1 before `git commit`; never runs evals itself.
//
// The hook passes the shell command (EVAL_GATE_COMMAND) and its cwd (EVAL_GATE_CWD). From them,
// lib/staging.js decides which snapshot the commit will record (the index, or the working tree
// when the command stages everything), and the cases, the stamps file and the assets are all
// read from that one snapshot. Run by hand (no command given), it checks both the index and
// the working tree.
//
// Exit: 0 current (or nothing eval-covered touched), 1 stale or unpredictable, 3 could not check.

const { execFileSync } = require('node:child_process');
const { REPO_ROOT } = require('../lib/paths');
const { resolveExecutable } = require('../lib/exec');
const { indexSnapshot, worktreeSnapshot } = require('../lib/snapshot');
const { checkStamps, STAMP_MODEL } = require('../lib/stamps');
const { parseGitOps, decideSnapshot, isEvalRelevant } = require('../lib/staging');

function gitPaths(args) {
  return execFileSync(resolveExecutable('git'), ['-c', 'core.quotepath=off', ...args, '-z'], { cwd: REPO_ROOT, encoding: 'utf8' })
    .split('\0')
    .filter(Boolean);
}

function repoState() {
  const headToIndex = gitPaths(['diff', '--cached', '--name-only', '--no-renames']);
  const indexToWork = gitPaths(['diff', '--name-only', '--no-renames']);
  const untracked = gitPaths(['ls-files', '--others', '--exclude-standard']);
  const evalUntracked = untracked.filter(isEvalRelevant);
  const evalUnstaged = [...new Set([...indexToWork, ...untracked])].filter(isEvalRelevant);
  return {
    headToIndex,
    headToWork: [...new Set([...headToIndex, ...indexToWork, ...untracked])],
    evalUntracked,
    evalUnstaged,
    evalDirty: evalUnstaged.length > 0 || headToIndex.some(isEvalRelevant),
  };
}

function check(kind, state) {
  if (kind === 'index') return checkStamps(indexSnapshot(REPO_ROOT), state.headToIndex);
  return checkStamps(worktreeSnapshot(REPO_ROOT), state.headToWork);
}

function main() {
  const state = repoState();
  const command = process.env.EVAL_GATE_COMMAND;
  let kinds;
  if (command) {
    const decision = decideSnapshot(parseGitOps(command, { cwd: process.env.EVAL_GATE_CWD || REPO_ROOT, repoRoot: REPO_ROOT }), state);
    if (decision.block) {
      console.error(`The eval gate cannot tell what this commit will contain: ${decision.block}`);
      console.error('To commit anyway, add a line "Eval-Skip: <reason>" to the commit message.');
      return 1;
    }
    kinds = decision.check === 'none' ? [] : [decision.check];
  } else {
    kinds = ['index', 'worktree'];
  }

  const stale = [];
  const checked = new Set();
  for (const kind of kinds) {
    const r = check(kind, state);
    r.checked.forEach((a) => checked.add(a));
    for (const s of r.stale) stale.push({ ...s, kind });
  }
  if (stale.length === 0) {
    if (checked.size) console.log(`eval stamps current for: ${[...checked].join(', ')} (checked: ${kinds.join(' + ')})`);
    return 0;
  }
  console.error('Eval stamps are stale for assets this commit changes:');
  for (const s of stale) console.error(`  - ${s.asset} [${s.kind === 'index' ? 'staged content' : 'working tree'}]: ${s.reason}`);
  console.error(`Fix: (cd evals && npm run stamp)  # runs their cases on ${STAMP_MODEL}, writes evals/results/stamps.json`);
  console.error('then stage evals/results/stamps.json (with the asset files) and commit again.');
  console.error('To commit anyway, add a line "Eval-Skip: <reason>" to the commit message (the stamp stays stale).');
  return 1;
}

try {
  process.exit(main());
} catch (err) {
  console.error(`check-stamps could not run: ${err.message}`);
  process.exit(3);
}
