'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { normalise, hashFiles } = require('../lib/hash');
const { isGlobalInput, fileBelongsToAsset, assetPath } = require('../lib/assets');
const { checkStamps, applyStamps, staleReason, previousScores, emptyStamps, STAMP_MODEL } = require('../lib/stamps');

function fakeRepo() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-test-'));
  const write = (rel, text) => {
    fs.mkdirSync(path.dirname(path.join(root, rel)), { recursive: true });
    fs.writeFileSync(path.join(root, rel), text);
  };
  write('CLAUDE.md', '# Rentier\nUse decimal.\n');
  write('.claude/settings.json', '{"hooks":{}}');
  write('.claude/rules/domain-layer.md', '# Domain\n');
  write('.claude/skills/rentier-tax-rules/SKILL.md', '# Tax\n15%\n');
  write('.claude/skills/ef-core/SKILL.md', '# EF\n');
  write('evals/provider.js', 'module.exports = 1;\n');
  write('evals/results/stamps.json', '{}');
  return { root, write };
}

const taxCase = { id: 'tax-1', kind: 'knowledge', lift: false, assets: ['skill:rentier-tax-rules'] };
const mdCase = { id: 'md-1', kind: 'knowledge', lift: false, assets: ['claude-md'] };
const pass = (caseId, score = 1) => ({ caseId, verdict: 'pass', score });

test('normalise_CosmeticEdits_HashUnchanged', () => {
  assert.equal(normalise('a.md', 'x\r\ny  \n\n\n\nz\n<!-- note -->'), normalise('a.md', 'x\ny\n\nz'));
  assert.equal(normalise('a.ps1', '# comment\n$a = 1\n<#\nblock\n#>\n'), normalise('a.ps1', '$a = 1'));
  assert.equal(normalise('a.js', '// c\nconst a = 1;\n/* b */\n'), normalise('a.js', 'const a = 1;'));
  assert.equal(normalise('a.json', '{ "a": 1 }'), normalise('a.json', '{"a":1}'));
  assert.equal(normalise('a.yaml', '# c\nk: v\n'), normalise('a.yaml', 'k: v'));
});

test('normalise_MeaningfulEdits_HashChanged', () => {
  assert.notEqual(normalise('a.md', '# Tax 15%'), normalise('a.md', '# Tax 20%'));
  assert.notEqual(normalise('a.md', '# Heading'), normalise('a.md', 'Heading'), 'markdown headings are not comments');
  assert.notEqual(normalise('a.ps1', '#Requires -Version 7\n$a'), normalise('a.ps1', '$a'));
});

test('hashFiles_MissingPath_HashesAsAbsentNotThrow', () => {
  const { root } = fakeRepo();
  assert.equal(typeof hashFiles(root, []), 'string');
});

test('assets_PathMapping_GlobalAndOwnership', () => {
  const { root } = fakeRepo();
  assert.equal(assetPath(root, 'skill:ef-core'), '.claude/skills/ef-core');
  assert.equal(assetPath(root, 'hook:format-gate'), '.claude/hooks/format-gate.ps1');
  assert.equal(fileBelongsToAsset(root, '.claude/skills/ef-core/SKILL.md', 'skill:ef-core'), true);
  assert.equal(fileBelongsToAsset(root, '.claude/skills/ef-core-extra/SKILL.md', 'skill:ef-core'), false);
  assert.equal(isGlobalInput('CLAUDE.md'), true);
  assert.equal(isGlobalInput('.claude/rules/tests.md'), true);
  assert.equal(isGlobalInput('evals/cases/x/case.yaml'), true);
  assert.equal(isGlobalInput('evals/results/stamps.json'), false);
  assert.equal(isGlobalInput('evals/test/trace.test.js'), false);
  assert.equal(isGlobalInput('.claude/skills/ef-core/SKILL.md'), false);
  assert.equal(isGlobalInput('src/Rentier.Domain/Money.cs'), false);
});

test('applyStamps_ThenCheck_CurrentUntilAssetChanges', () => {
  const { root, write } = fakeRepo();
  const cases = [taxCase, mdCase];
  const { stamps, stamped } = applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [pass('tax-1'), pass('md-1')], model: STAMP_MODEL });
  assert.deepEqual(stamped.sort(), ['claude-md', 'skill:rentier-tax-rules']);

  assert.deepEqual(checkStamps(root, cases, stamps, ['.claude/skills/rentier-tax-rules/SKILL.md']).stale, []);

  write('.claude/skills/rentier-tax-rules/SKILL.md', '# Tax\n20%\n');
  const r = checkStamps(root, cases, stamps, ['.claude/skills/rentier-tax-rules/SKILL.md']);
  assert.deepEqual(r.checked, ['skill:rentier-tax-rules'], 'only the touched asset is checked');
  assert.equal(r.stale[0].reason, 'asset changed since its stamp');
});

test('checkStamps_GlobalInputChanged_AllCoveredAssetsStale', () => {
  const { root, write } = fakeRepo();
  const cases = [taxCase, mdCase];
  const { stamps } = applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [pass('tax-1'), pass('md-1')], model: STAMP_MODEL });
  write('.claude/settings.json', '{"hooks":{"X":[]}}');
  const r = checkStamps(root, cases, stamps, ['.claude/settings.json']);
  assert.equal(r.stale.length, 2);
  assert.match(r.stale[0].reason, /global inputs changed/);
});

test('checkStamps_CosmeticEditOrUncoveredFile_NotStale', () => {
  const { root, write } = fakeRepo();
  const cases = [taxCase];
  const { stamps } = applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [pass('tax-1')], model: STAMP_MODEL });
  write('.claude/skills/rentier-tax-rules/SKILL.md', '# Tax\r\n15%   \r\n\r\n\r\n<!-- reworded later -->\r\n');
  assert.deepEqual(checkStamps(root, cases, stamps, ['.claude/skills/rentier-tax-rules/SKILL.md']).stale, []);
  assert.deepEqual(checkStamps(root, cases, stamps, ['.claude/skills/ef-core/SKILL.md', 'src/x.cs']).checked, []);
});

test('applyStamps_GuardRails_RefuseOrSkip', () => {
  const { root } = fakeRepo();
  const cases = [taxCase, mdCase];
  assert.throws(() => applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [pass('tax-1')], model: 'claude-sonnet-5-5' }), /can only be written/);
  assert.throws(() => applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [{ caseId: 'tax-1', verdict: 'error', score: 0 }], model: STAMP_MODEL }), /errors/);
  const r = applyStamps({ repoRoot: root, cases, stamps: emptyStamps(), verdicts: [{ caseId: 'tax-1', verdict: 'fail', score: 0 }], model: STAMP_MODEL });
  assert.deepEqual(r.stamped, []);
  assert.deepEqual(r.skipped.map((s) => s.reason).sort(), ['a case failed', 'not all of its cases ran']);
});

test('staleReason_CaseSetOrModelChanged_Stale', () => {
  const entry = { model: STAMP_MODEL, global: 'g', hash: 'h', cases: { a: { verdict: 'pass', score: 1 } } };
  const hashes = { global: 'g', assets: { x: 'h' } };
  assert.equal(staleReason(entry, 'x', hashes, ['a']), null);
  assert.equal(staleReason(entry, 'x', hashes, ['a', 'b']), 'its set of cases changed');
  assert.match(staleReason({ ...entry, model: 'claude-sonnet-5-5' }, 'x', hashes, ['a']), /gate needs/);
  assert.equal(staleReason(undefined, 'x', hashes, ['a']), 'never stamped');
});

test('previousScores_CaseInSeveralAssets_TakesMax', () => {
  const stamps = { schema: 1, assets: { a: { cases: { c1: { score: 0.5 } } }, b: { cases: { c1: { score: 0.8 }, c2: { score: 1 } } } } };
  assert.deepEqual(previousScores(stamps), { c1: 0.8, c2: 1 });
});
