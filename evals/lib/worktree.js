'use strict';
// One throwaway git worktree per run.
//
// The FIXTURE (source code) comes from the commit the case pins, so code-change cases are
// reproducible. The Claude Code CONFIG under test (CLAUDE.md + .claude/) comes from the eval's
// input snapshot: the frozen copy scripts/run.js takes of the working tree when the eval starts
// (or, outside run.js, the live working tree). So an uncommitted edit to a skill is what gets
// evaluated, and an edit made while the eval runs is not. Only files git would track are in a
// snapshot (gitignored ones such as .claude/settings.local.json stay behind, so the "local"
// settings source is empty).

const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const { execFileSync } = require('node:child_process');
const { REPO_ROOT, WORKTREE_ROOT } = require('./paths');
const { assetPath } = require('./assets');
const { killWindowsProcessTree, resolveExecutable } = require('./exec');
const { filesUnder } = require('./snapshot');

const CONFIG_PATHS = ['CLAUDE.md', '.claude'];

function git(args, cwd = REPO_ROOT) {
  return execFileSync(resolveExecutable('git'), ['-c', 'core.longpaths=true', ...args], {
    cwd,
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'],
    maxBuffer: 64 * 1024 * 1024,
  });
}

function overlayConfig(worktree, inputs) {
  for (const p of CONFIG_PATHS) fs.rmSync(path.join(worktree, p), { recursive: true, force: true });
  for (const rel of CONFIG_PATHS.flatMap((p) => filesUnder(inputs, p))) {
    const dest = path.join(worktree, rel);
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, inputs.read(rel));
  }
}

const EVALS_IDENTITY = ['-c', 'user.name=evals', '-c', 'user.email=evals@localhost'];

/**
 * Turn the worktree into its own one-commit repository. A worktree shares the source repository's
 * refs and objects, so even with a parentless HEAD `git log --all` would lead to older content.
 */
function detachFromSourceHistory(worktree) {
  fs.rmSync(path.join(worktree, '.git'), { force: true });
  git(['init', '-q'], worktree);
  git(['add', '-A'], worktree);
  git([...EVALS_IDENTITY, 'commit', '-q', '--no-verify', '-m', 'evals: fixture'], worktree);
}

/**
 * Create a worktree for one run.
 * @param {{ commit: string, inputs: object, removeAssets?: string[], hideHistory?: boolean, label?: string, repoRoot?: string }} opts
 *   inputs: the snapshot (see snapshot.js) to take CLAUDE.md and .claude/ from
 *   hideHistory: for lift cases; otherwise a run without the asset reads it from git history
 * @returns {string} absolute worktree path
 */
function createWorktree({ commit, inputs, removeAssets = [], hideHistory = false, label = 'run', repoRoot = REPO_ROOT }) {
  fs.mkdirSync(WORKTREE_ROOT, { recursive: true });
  const id = `${label.replace(/[^\w-]/g, '').slice(0, 24)}-${crypto.randomBytes(3).toString('hex')}`;
  const worktree = path.join(WORKTREE_ROOT, id);
  git(['worktree', 'add', '--detach', worktree, commit], repoRoot);
  try {
    overlayConfig(worktree, inputs);
    for (const asset of removeAssets) {
      fs.rmSync(path.join(worktree, assetPath(inputs, asset)), { recursive: true, force: true });
    }
    // Make the overlay the new baseline, so `git status` after the run shows only the agent's edits.
    if (hideHistory) detachFromSourceHistory(worktree);
    else {
      git(['add', '-A', '--', ...CONFIG_PATHS], worktree);
      git([...EVALS_IDENTITY, 'commit', '-q', '--no-verify', '--allow-empty', '-m', 'evals: overlay config'], worktree);
    }
  } catch (err) {
    removeWorktree(worktree, repoRoot);
    throw err;
  }
  return worktree;
}

function sleep(ms) {
  Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
}

/**
 * Kill processes the session left running in the worktree (e.g. graphify-session.ps1's
 * background graph build, which on Windows keeps the directory locked), with their children.
 */
function killStrayProcesses(worktree) {
  try {
    if (process.platform === 'win32') {
      const needle = worktree.replaceAll("'", "''");
      // Never kill ourselves or an ancestor (a shell that launched the eval may mention the path).
      const script = [
        '$all = @{}; Get-CimInstance Win32_Process | ForEach-Object { $all[[int]$_.ProcessId] = $_ }',
        `$keep = @{}; $p = ${process.pid}`,
        'while ($p -and $all.ContainsKey($p) -and -not $keep.ContainsKey($p)) { $keep[$p] = 1; $p = [int]$all[$p].ParentProcessId }',
        '$keep[$PID] = 1',
        `$all.Values | Where-Object { $_.CommandLine -and $_.CommandLine.Contains('${needle}') -and -not $keep.ContainsKey([int]$_.ProcessId) } | ForEach-Object { $_.ProcessId }`,
      ].join('; ');
      const pids = execFileSync(resolveExecutable('pwsh'), ['-NoProfile', '-NonInteractive', '-Command', script], { encoding: 'utf8' })
        .split(/\r?\n/)
        .map((s) => s.trim())
        .filter((s) => /^\d+$/.test(s));
      for (const pid of pids) {
        killWindowsProcessTree(pid);
      }
    } else {
      const self = new Set([String(process.pid), String(process.ppid)]);
      const pids = execFileSync(resolveExecutable('pgrep'), ['-f', worktree], { encoding: 'utf8' })
        .split('\n')
        .map((s) => s.trim())
        .filter((s) => /^\d+$/.test(s) && !self.has(s));
      for (const pid of pids) {
        try {
          process.kill(Number(pid), 'SIGKILL');
        } catch {
          // exited on its own meanwhile
        }
      }
    }
  } catch {
    // pgrep exits 1 when nothing matched; a missing pwsh just means we cannot help here
  }
}

/**
 * Remove a worktree. Kills stray background processes first, then retries because build
 * servers can hold files briefly. Returns false (and warns) if the directory survives.
 */
function removeWorktree(worktree, sourceRoot = REPO_ROOT) {
  if (process.env.EVALS_KEEP_WORKTREES === '1') return true;
  killStrayProcesses(worktree);
  for (let attempt = 0; attempt < 5; attempt++) {
    try {
      fs.rmSync(worktree, { recursive: true, force: true, maxRetries: 3, retryDelay: 200 });
      break;
    } catch {
      sleep(1000 * (attempt + 1));
    }
  }
  try {
    git(['worktree', 'prune'], sourceRoot);
  } catch {
    // prune is housekeeping; a failure here must not fail the run
  }
  const removed = !fs.existsSync(worktree);
  if (!removed) console.error(`evals: warning: could not remove worktree ${worktree}; delete it by hand and run \`git worktree prune\``);
  return removed;
}

/** Files the agent changed relative to the overlay commit: [{ status, file }] */
function changedFiles(worktree) {
  const out = git(['status', '--porcelain', '--untracked-files=all', '-z'], worktree);
  const entries = out.split('\0').filter(Boolean);
  const changes = [];
  for (let i = 0; i < entries.length; i++) {
    const status = entries[i].slice(0, 2);
    const file = entries[i].slice(3);
    changes.push({ status, file });
    if (status.startsWith('R') || status.startsWith('C')) i++; // -z puts the rename source next
  }
  return changes;
}

module.exports = { createWorktree, removeWorktree, changedFiles, git };
