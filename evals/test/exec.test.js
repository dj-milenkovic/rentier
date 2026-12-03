'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { resolveExecutable } = require('../lib/exec');
const { byCodeUnit } = require('../lib/compare');

const EXE = process.platform === 'win32' ? '.exe' : '';

function withPath(entries, fn) {
  const saved = process.env.PATH;
  process.env.PATH = entries.join(path.delimiter);
  try {
    return fn();
  } finally {
    process.env.PATH = saved;
  }
}

function makeToolDir(name) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-exec-'));
  const file = path.join(dir, name + EXE);
  fs.writeFileSync(file, '');
  fs.chmodSync(file, 0o755);
  return { dir, file };
}

test('resolveExecutable_ToolOnAbsolutePathEntry_ReturnsItsAbsolutePath', () => {
  const { dir, file } = makeToolDir('evals-tool');
  try {
    assert.equal(withPath([dir], () => resolveExecutable('evals-tool')), file);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('resolveExecutable_ToolOnlyOnRelativePathEntry_IsNotResolved', () => {
  const { dir } = makeToolDir('evals-tool');
  try {
    const relative = path.relative(process.cwd(), dir);
    assert.equal(withPath([relative], () => resolveExecutable('evals-tool')), 'evals-tool');
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('resolveExecutable_UnknownOrAbsoluteName_IsReturnedUnchanged', () => {
  assert.equal(withPath([os.tmpdir()], () => resolveExecutable('evals-no-such-tool')), 'evals-no-such-tool');
  const absolute = path.resolve('/some/where/tool');
  assert.equal(resolveExecutable(absolute), absolute);
});

test('byCodeUnit_MixedCase_OrdersByCodeUnitNotLocale', () => {
  assert.deepEqual(['b', 'B', 'a', 'A', 'a/b', 'a-b'].sort(byCodeUnit), ['A', 'B', 'a', 'a-b', 'a/b', 'b']);
  assert.equal(byCodeUnit('x', 'x'), 0);
});
