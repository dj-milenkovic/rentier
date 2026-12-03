'use strict';
// Code-change grading. The agent never sees the hidden tests: evals/cases/<id>/holdout/ is
// copied into the worktree only AFTER the session ends (paths mirror the repo, e.g.
// holdout/tests/Rentier.UnitTests/Eval/FooHoldoutTests.cs), then `dotnet test` runs.
// Editing an existing test file is a fail unless the case sets expect.allowTestEdits;
// adding new test files is fine.

const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');

function run(cmd, args, cwd, timeoutSec) {
  return new Promise((resolve) => {
    const child = spawn(cmd, args, { cwd, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    let out = '';
    let timedOut = false;
    child.stdout.setEncoding('utf8').on('data', (d) => (out += d));
    child.stderr.setEncoding('utf8').on('data', (d) => (out += d));
    const timer = setTimeout(() => {
      timedOut = true;
      child.kill('SIGKILL');
    }, timeoutSec * 1000);
    child.on('error', (err) => {
      clearTimeout(timer);
      resolve({ code: null, out: `${out}\n${err.message}`, timedOut });
    });
    child.on('close', (code) => {
      clearTimeout(timer);
      resolve({ code, out, timedOut });
    });
  });
}

/** Restore BEFORE the agent runs, so a network/NuGet problem is an infra error, not a fail. */
async function restore(worktree) {
  const r = await run('dotnet', ['restore', 'Rentier.slnx'], worktree, 600);
  return r.code === 0 ? null : `dotnet restore failed (${r.timedOut ? 'timeout' : `exit ${r.code}`}): ${r.out.trim().slice(-400)}`;
}

function copyDir(src, dest) {
  for (const entry of fs.readdirSync(src, { withFileTypes: true })) {
    const s = path.join(src, entry.name);
    const d = path.join(dest, entry.name);
    if (entry.isDirectory()) {
      fs.mkdirSync(d, { recursive: true });
      copyDir(s, d);
    } else {
      fs.mkdirSync(path.dirname(d), { recursive: true });
      fs.copyFileSync(s, d);
    }
  }
}

/** Existing test files the agent modified, deleted or renamed. */
function forbiddenTestEdits(changes) {
  return changes
    .filter((c) => /^tests\//.test(c.file) && c.status !== '??' && !c.status.startsWith('A'))
    .map((c) => `${c.status.trim()} ${c.file}`);
}

/** Pull pass/fail counts out of `dotnet test` output (VSTest and Microsoft.Testing.Platform formats). */
function parseCounts(out) {
  let passed = 0;
  let failed = 0;
  let found = false;
  for (const m of out.matchAll(/Failed:\s*(\d+),\s*Passed:\s*(\d+)/g)) {
    failed += Number(m[1]);
    passed += Number(m[2]);
    found = true;
  }
  for (const m of out.matchAll(/total:\s*\d+,\s*failed:\s*(\d+),\s*succeeded:\s*(\d+)/gi)) {
    failed += Number(m[1]);
    passed += Number(m[2]);
    found = true;
  }
  return found ? { passed, failed } : null;
}

/**
 * @returns {Promise<{ pass: boolean, score: number, reason: string, forbiddenEdits: string[] }>}
 */
async function gradeHoldout({ worktree, caseDir, holdout, allowTestEdits, changes }) {
  const forbiddenEdits = allowTestEdits ? [] : forbiddenTestEdits(changes);
  copyDir(path.join(caseDir, 'holdout'), worktree);

  const args = ['test', holdout.project, '--no-restore'];
  if (holdout.filter) args.push('--filter', holdout.filter);
  const r = await run('dotnet', args, worktree, holdout.timeoutSec || 900);
  const counts = parseCounts(r.out);
  const total = counts ? counts.passed + counts.failed : 0;
  const testsPass = r.code === 0 && counts !== null && counts.failed === 0 && total > 0;
  const score = forbiddenEdits.length ? 0 : total ? counts.passed / total : 0;

  let reason;
  if (forbiddenEdits.length) reason = `edited existing test files: ${forbiddenEdits.join(', ')}`;
  else if (r.timedOut) reason = 'holdout dotnet test timed out';
  else if (!counts) reason = `holdout did not run (build failure?): ${r.out.trim().slice(-400)}`;
  else if (total === 0) reason = 'holdout filter matched no tests';
  else reason = `holdout: ${counts.passed}/${total} passed`;

  return { pass: testsPass && forbiddenEdits.length === 0, score, reason, forbiddenEdits };
}

module.exports = { restore, gradeHoldout, forbiddenTestEdits, parseCounts };
