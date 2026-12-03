#!/usr/bin/env node
'use strict';
// Are the stamps current for every eval-covered asset this change touches?
// Used by .claude/hooks/eval-gate.ps1 before `git commit`; never runs evals itself.
//
// "This change" = everything that differs from HEAD in the index or working tree, plus
// untracked files (the commit's final content is unknown while `git add` may still run).
//
// Exit: 0 current (or nothing eval-covered touched), 1 stale, 3 could not check.

const { execFileSync } = require('node:child_process');
const { REPO_ROOT } = require('../lib/paths');
const { loadCases } = require('../lib/cases');
const { loadStamps, checkStamps, STAMP_MODEL } = require('../lib/stamps');

function changedFiles(repoRoot) {
  const out = execFileSync('git', ['status', '--porcelain', '--untracked-files=all', '-z'], {
    cwd: repoRoot,
    encoding: 'utf8',
  });
  const entries = out.split('\0').filter(Boolean);
  const files = [];
  for (let i = 0; i < entries.length; i++) {
    const status = entries[i].slice(0, 2);
    files.push(entries[i].slice(3));
    if (status.startsWith('R') || status.startsWith('C')) files.push(entries[++i]); // rename source
  }
  return files;
}

function main() {
  const cases = loadCases();
  const { checked, stale } = checkStamps(REPO_ROOT, cases, loadStamps(), changedFiles(REPO_ROOT));
  if (stale.length === 0) {
    if (checked.length) console.log(`eval stamps current for: ${checked.join(', ')}`);
    return 0;
  }
  console.error('Eval stamps are stale for assets this commit changes:');
  for (const s of stale) console.error(`  - ${s.asset}: ${s.reason}`);
  console.error(`Fix: (cd evals && npm run stamp)  # runs their cases on ${STAMP_MODEL}, writes evals/results/stamps.json`);
  console.error('then stage evals/results/stamps.json and commit again.');
  console.error('To commit anyway, add a line "Eval-Skip: <reason>" to the commit message (the stamp stays stale).');
  return 1;
}

try {
  process.exit(main());
} catch (err) {
  console.error(`check-stamps could not run: ${err.message}`);
  process.exit(3);
}
