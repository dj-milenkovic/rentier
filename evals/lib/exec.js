'use strict';
// Child-process helpers. Commands are resolved to an absolute path before they are spawned, from
// absolute PATH entries only (a relative entry such as "." would run whatever the current
// directory holds), so a spawn never depends on where the process happens to be started.

const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');

// CreateProcess adds ".exe" itself; ".cmd"/".bat" shims need a shell and are resolved by their callers.
const WINDOWS_EXTENSIONS = ['.exe', '.com'];

function candidateNames(name) {
  if (process.platform !== 'win32' || path.extname(name)) return [name];
  return WINDOWS_EXTENSIONS.map((ext) => name + ext);
}

function isExecutableFile(file) {
  try {
    if (!fs.statSync(file).isFile()) return false;
    if (process.platform !== 'win32') fs.accessSync(file, fs.constants.X_OK);
    return true;
  } catch {
    return false;
  }
}

/**
 * The absolute path of `name` on PATH. A name that is already absolute, or that PATH does not
 * hold, comes back unchanged, so the spawn itself reports a missing program (ENOENT) as before.
 */
function resolveExecutable(name) {
  if (path.isAbsolute(name)) return name;
  for (const dir of (process.env.PATH || '').split(path.delimiter)) {
    if (!path.isAbsolute(dir)) continue;
    for (const candidate of candidateNames(name)) {
      const file = path.join(dir, candidate);
      if (isExecutableFile(file)) return file;
    }
  }
  return name;
}

/** End a Windows process and everything it started. A process that is already gone is fine. */
function killWindowsProcessTree(pid) {
  try {
    execFileSync(resolveExecutable('taskkill'), ['/pid', String(pid), '/T', '/F'], { stdio: 'ignore' });
  } catch {
    // already gone
  }
}

/** Kill a spawned child with its descendants (`dotnet test` leaves testhost processes behind otherwise). */
function killTree(child) {
  if (!child.pid) return;
  if (process.platform === 'win32') killWindowsProcessTree(child.pid);
  else child.kill('SIGKILL');
}

// Build servers outlive the `dotnet` command that started them and keep files of the worktree open,
// which on Windows makes the worktree impossible to delete. Their command line does not name the
// worktree, so they cannot be found and killed afterwards: do not start them at all.
const NO_BUILD_SERVERS = {
  MSBUILDDISABLENODEREUSE: '1',
  DOTNET_CLI_USE_MSBUILD_SERVER: '0',
  UseSharedCompilation: 'false',
};

module.exports = { NO_BUILD_SERVERS, resolveExecutable, killWindowsProcessTree, killTree };
