'use strict';
// A snapshot is one consistent view of the repo's files: { root, files, has(rel), read(rel) },
// where read() returns the file's raw bytes (a Buffer).
// Hashing, case loading and stamp checking always read cases, stamps and assets from the SAME
// snapshot, so a stamp can only ever vouch for the content it was checked against.
//
//   worktreeSnapshot  what git sees in the working tree (tracked + untracked, minus ignored)
//   indexSnapshot     the staged content: exactly what a plain `git commit` records
//   dirSnapshot       a plain directory, e.g. the frozen input copy an eval run works from

const fs = require('node:fs');
const path = require('node:path');
const { execFileSync, spawnSync } = require('node:child_process');
const { byCodeUnit } = require('./compare');
const { resolveExecutable } = require('./exec');

const toPosix = (p) => p.split(path.sep).join('/');

function gitZ(args, cwd) {
  return execFileSync(resolveExecutable('git'), ['-c', 'core.quotepath=off', ...args], {
    cwd,
    encoding: 'utf8',
    maxBuffer: 256 * 1024 * 1024,
  })
    .split('\0')
    .filter(Boolean);
}

function make(root, files, read) {
  const sorted = [...new Set(files)].sort(byCodeUnit);
  const set = new Set(sorted);
  return {
    root,
    files: sorted,
    has: (rel) => set.has(rel),
    read: (rel) => {
      if (!set.has(rel)) throw new Error(`not in snapshot: ${rel}`);
      return read(rel);
    },
  };
}

function worktreeSnapshot(repoRoot) {
  const files = gitZ(['ls-files', '--cached', '--others', '--exclude-standard', '-z'], repoRoot).filter((f) =>
    fs.existsSync(path.join(repoRoot, f)),
  );
  return make(repoRoot, files, (rel) => fs.readFileSync(path.join(repoRoot, rel)));
}

function indexSnapshot(repoRoot) {
  // "<mode> <sha> <stage>\t<path>"; stage > 0 only during a conflicted merge, which cannot commit.
  const entries = gitZ(['ls-files', '--stage', '-z'], repoRoot)
    .map((line) => /^(\d+) ([0-9a-f]+) (\d)\t(.*)$/s.exec(line))
    .filter((m) => m?.[3] === '0' && m[1] !== '160000');
  const sha = new Map(entries.map((m) => [m[4], m[2]]));
  const cache = new Map();
  const read = (rel) => {
    if (!cache.has(rel)) {
      const r = spawnSync(resolveExecutable('git'), ['cat-file', 'blob', sha.get(rel)], {
        cwd: repoRoot,
        maxBuffer: 256 * 1024 * 1024,
      });
      if (r.status !== 0) throw new Error(`git cat-file failed for ${rel}: ${r.stderr}`);
      cache.set(rel, r.stdout);
    }
    return cache.get(rel);
  };
  return make(null, [...sha.keys()], read);
}

function dirSnapshot(root) {
  const files = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.isFile()) files.push(toPosix(path.relative(root, full)));
    }
  };
  if (fs.existsSync(root)) walk(root);
  return make(root, files, (rel) => fs.readFileSync(path.join(root, rel)));
}

/** Files at `rel` (a file, or everything under a directory) in the snapshot. */
function filesUnder(snapshot, rel) {
  return snapshot.files.filter((f) => f === rel || f.startsWith(`${rel}/`));
}

/** Copy `prefixes` of a snapshot into `destRoot` (a frozen, self-contained input copy). */
function freeze(snapshot, prefixes, destRoot) {
  fs.rmSync(destRoot, { recursive: true, force: true });
  for (const rel of prefixes.flatMap((p) => filesUnder(snapshot, p))) {
    const dest = path.join(destRoot, rel);
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, snapshot.read(rel));
  }
  return dirSnapshot(destRoot);
}

module.exports = { worktreeSnapshot, indexSnapshot, dirSnapshot, filesUnder, freeze, toPosix };
