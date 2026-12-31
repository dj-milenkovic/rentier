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

const LEFTOVER_MAX_AGE_MS = 24 * 60 * 60 * 1000;
const KEPT_PREFIX = 'keep-';

const CONFIG_PATHS = ['CLAUDE.md', '.claude'];
const EVALS_DIR = 'evals';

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
 * A folder name under WORKTREE_ROOT that says which process owns it (see removeLeftovers). Kept
 * short because of the Windows path limit (see paths.js).
 */
function tempName(label) {
  const kept = process.env.EVALS_KEEP_WORKTREES === '1' ? KEPT_PREFIX : '';
  const safeLabel = label.replace(/[^\w-]/g, '').slice(0, 18);
  return `${kept}${safeLabel}-${process.pid}-${crypto.randomBytes(3).toString('hex')}`;
}

function isRunning(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err.code === 'EPERM';
  }
}

/** Is this folder left over from an eval that is gone? Unrecognised names only count once they are a day old. */
function isLeftover(dir, name) {
  if (name.startsWith(KEPT_PREFIX)) return false;
  const owner = /-(\d+)-[0-9a-f]{6}$/.exec(name);
  if (owner) return !isRunning(Number(owner[1]));
  return Date.now() - fs.statSync(dir).mtimeMs > LEFTOVER_MAX_AGE_MS;
}

/**
 * Remove what earlier evals could not (a file still locked on Windows, a killed run). Folders of an
 * eval that is still running, and worktrees kept with EVALS_KEEP_WORKTREES=1, stay.
 * @returns {string[]} names of the removed folders
 */
function removeLeftovers(root = WORKTREE_ROOT, sourceRoot = REPO_ROOT) {
  if (!fs.existsSync(root)) return [];
  return fs
    .readdirSync(root, { withFileTypes: true })
    .filter((e) => e.isDirectory() && isLeftover(path.join(root, e.name), e.name))
    .map((e) => e.name)
    .filter((name) => deleteWorktree(path.join(root, name), sourceRoot));
}

/**
 * Create a worktree for one run. It never holds evals/: the fixture's copy has the hidden tests and
 * expected answers of the cases that existed at that commit.
 * @param {{ commit: string, inputs: object, removeAssets?: string[], hideHistory?: boolean, label?: string, repoRoot?: string }} opts
 *   inputs: the snapshot (see snapshot.js) to take CLAUDE.md and .claude/ from
 *   hideHistory: see hidesHistory in cases.js
 * @returns {string} absolute worktree path
 */
function createWorktree({ commit, inputs, removeAssets = [], hideHistory = false, label = 'run', repoRoot = REPO_ROOT }) {
  fs.mkdirSync(WORKTREE_ROOT, { recursive: true });
  const id = tempName(label);
  const worktree = path.join(WORKTREE_ROOT, id);
  git(['worktree', 'add', '--detach', worktree, commit], repoRoot);
  try {
    fs.rmSync(path.join(worktree, EVALS_DIR), { recursive: true, force: true });
    overlayConfig(worktree, inputs);
    for (const asset of removeAssets) {
      fs.rmSync(path.join(worktree, assetPath(inputs, asset)), { recursive: true, force: true });
    }
    // Make the overlay the new baseline, so `git status` after the run shows only the agent's edits.
    if (hideHistory) detachFromSourceHistory(worktree);
    else {
      git(['add', '-A'], worktree);
      git([...EVALS_IDENTITY, 'commit', '-q', '--no-verify', '--allow-empty', '-m', 'evals: overlay config'], worktree);
    }
  } catch (err) {
    removeWorktree(worktree, repoRoot);
    throw err;
  }
  return worktree;
}

/** The commits in `commits` this clone does not have (a shallow clone, or a deleted branch). */
function missingCommits(commits, repoRoot = REPO_ROOT) {
  return [...new Set(commits)].filter((commit) => {
    try {
      git(['cat-file', '-e', `${commit}^{commit}`], repoRoot);
      return false;
    } catch {
      return true;
    }
  });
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
  return deleteWorktree(worktree, sourceRoot);
}

function deleteWorktree(worktree, sourceRoot) {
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
  if (!removed) console.error(`evals: warning: could not remove worktree ${worktree}; the next eval tries again`);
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

module.exports = { missingCommits, createWorktree, removeWorktree, removeLeftovers, tempName, changedFiles, git };
