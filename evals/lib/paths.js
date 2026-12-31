'use strict';
// Shared locations. The repo root is the parent of evals/.

const os = require('node:os');
const path = require('node:path');

const EVALS_DIR = path.resolve(__dirname, '..');
const REPO_ROOT = path.resolve(EVALS_DIR, '..');
const RESULTS_DIR = path.join(EVALS_DIR, 'results');
const STAMPS_FILE = path.join(RESULTS_DIR, 'stamps.json');
const RAW_RESULTS_FILE = path.join(RESULTS_DIR, 'raw', 'latest.json');

// Worktrees live under a SHORT root: the repo has test snapshot files whose names alone are
// ~150 chars, so a deep root (e.g. a session scratchpad) blows the Windows 260-char limit.
const WORKTREE_ROOT = process.env.EVALS_WORKTREE_ROOT || path.join(os.tmpdir(), 'rentier-evals');

// Set by scripts/run.js: the frozen copy of CLAUDE.md, .claude/ and evals/ that every run in
// this eval uses, so an edit made while it runs cannot leak into it (or into its stamp).
const INPUT_DIR_ENV = 'EVALS_INPUT_DIR';

// Set by scripts/run.js: minutes a run may wait for a usage limit to reset (see retry.js).
const MAX_WAIT_ENV = 'EVALS_MAX_WAIT_MIN';

module.exports = {
  EVALS_DIR,
  REPO_ROOT,
  RESULTS_DIR,
  STAMPS_FILE,
  RAW_RESULTS_FILE,
  WORKTREE_ROOT,
  INPUT_DIR_ENV,
  MAX_WAIT_ENV,
};
