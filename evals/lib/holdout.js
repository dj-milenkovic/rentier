'use strict';
// Code-change grading. The agent never sees the hidden tests: evals/cases/<id>/holdout/ is
// copied into the worktree only AFTER the session ends (paths mirror the repo, e.g.
// holdout/tests/Rentier.UnitTests/Eval/FooHoldoutTests.cs), then `dotnet test` runs.
// Editing an existing test file is a fail unless the case sets expect.allowTestEdits;
// adding new test files is fine.

const fs = require('node:fs');
const path = require('node:path');
const { spawn, execFileSync } = require('node:child_process');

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

/** @returns {Promise<{ code: number|null, out: string, timedOut: boolean, spawnError: string|null }>} */
function run(cmd, args, cwd, timeoutSec) {
  return new Promise((resolve) => {
    const child = spawn(cmd, args, { cwd, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    let out = '';
    let timedOut = false;
    let spawnError = null;
    let settled = false;
    child.stdout.setEncoding('utf8').on('data', (d) => (out += d));
    child.stderr.setEncoding('utf8').on('data', (d) => (out += d));
    const timer = setTimeout(() => {
      timedOut = true;
      killTree(child); // dotnet test leaves testhost children behind otherwise
    }, timeoutSec * 1000);
    const settle = (code) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      resolve({ code, out, timedOut, spawnError });
    };
    // A spawn failure emits 'error' and may or may not emit 'close' afterwards.
    child.on('error', (err) => {
      spawnError = err.message;
      settle(null);
    });
    child.on('close', (code) => settle(code));
  });
}

/** Restore BEFORE the agent runs, so a network/NuGet problem is an infra error, not a fail. */
async function restore(worktree) {
  const r = await run('dotnet', ['restore', 'Rentier.slnx'], worktree, 600);
  if (r.spawnError) return `could not start dotnet restore: ${r.spawnError}`;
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
 * Turn a holdout `dotnet test` invocation into a run grade. Runner problems are classified
 * BEFORE any counts are scored, so a run that timed out, crashed or exited non-zero can never
 * earn full credit (lift compares scores, so a stray 1.0 could otherwise help earn a stamp):
 *   could not start dotnet          -> infra error (says nothing about the agent)
 *   edited existing tests           -> fail, score 0
 *   timed out                       -> fail, score 0 (a hang in the agent's code, or no result)
 *   no test counts in the output    -> fail, score 0 (the agent's code does not build)
 *   no tests matched the filter     -> fail, score 0
 *   non-zero exit, no test failed   -> fail, score 0 (test host crash or a later build error)
 *   non-zero exit, some tests failed-> fail, score = passed / total
 *   exit 0, all passed              -> pass, score 1
 * @returns {{ infraError?: string, pass: boolean, score: number, reason: string }}
 */
function scoreHoldout({ code, out, timedOut, spawnError }, forbiddenEdits) {
  if (spawnError) return { infraError: `could not start dotnet test: ${spawnError}`, pass: false, score: 0, reason: spawnError };
  const fail = (reason) => ({ pass: false, score: 0, reason });
  if (forbiddenEdits.length) return fail(`edited existing test files: ${forbiddenEdits.join(', ')}`);
  if (timedOut) return fail('holdout dotnet test timed out');
  const counts = parseCounts(out);
  if (!counts) return fail(`holdout did not run (build failure?): ${out.trim().slice(-400)}`);
  const total = counts.passed + counts.failed;
  if (total === 0) return fail('holdout filter matched no tests');
  if (code !== 0 && counts.failed === 0) {
    return fail(`dotnet test exited ${code} although no test failed (test host crash or build error?): ${out.trim().slice(-300)}`);
  }
  const reason = `holdout: ${counts.passed}/${total} passed`;
  if (code !== 0 || counts.failed > 0) return { pass: false, score: counts.passed / total, reason };
  return { pass: true, score: 1, reason };
}

/** @returns {Promise<{ infraError?: string, pass: boolean, score: number, reason: string, forbiddenEdits: string[] }>} */
async function gradeHoldout({ worktree, caseDir, holdout, allowTestEdits, changes }) {
  const forbiddenEdits = allowTestEdits ? [] : forbiddenTestEdits(changes);
  copyDir(path.join(caseDir, 'holdout'), worktree);

  const args = ['test', holdout.project, '--no-restore'];
  if (holdout.filter) args.push('--filter', holdout.filter);
  const r = await run('dotnet', args, worktree, holdout.timeoutSec || 900);
  return { ...scoreHoldout(r, forbiddenEdits), forbiddenEdits };
}

module.exports = { restore, gradeHoldout, scoreHoldout, forbiddenTestEdits, parseCounts };
