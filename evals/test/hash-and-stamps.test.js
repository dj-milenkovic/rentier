'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { normalise, hashFiles } = require('../lib/hash');
const { isGlobalInput, fileBelongsToAsset, assetPath } = require('../lib/assets');
const { worktreeSnapshot, indexSnapshot, dirSnapshot, freeze } = require('../lib/snapshot');
const {
  checkStamps,
  applyStamps,
  casesForChange,
  staleReason,
  previousScores,
  emptyStamps,
  computeHashes,
  sameHashes,
  loadStamps,
  STAMP_MODEL,
} = require('../lib/stamps');
const { loadCases } = require('../lib/cases');

const SHA = 'a'.repeat(40);
const caseYaml = (id, asset) =>
  `id: ${id}\nkind: knowledge\nassets: [${asset}]\ncommit: ${SHA}\nprompt: |\n  q\nexpect:\n  regex: ['x']\n`;

/** In-memory snapshot: { 'rel/path': 'content' } */
function mem(files) {
  const map = new Map(Object.entries(files));
  return {
    root: null,
    files: [...map.keys()].sort(),
    has: (rel) => map.has(rel),
    read: (rel) => Buffer.from(map.get(rel)),
  };
}

function baseFiles(extra = {}) {
  return {
    'CLAUDE.md': '# Rentier\nUse decimal.\n',
    '.claude/settings.json': '{"hooks":{}}',
    '.claude/rules/domain-layer.md': '# Domain\n',
    '.claude/skills/rentier-tax-rules/SKILL.md': '# Tax\n15%\n',
    '.claude/skills/ef-core/SKILL.md': '# EF\n',
    'evals/provider.js': 'module.exports = 1;\n',
    'evals/cases/tax-1/case.yaml': caseYaml('tax-1', 'skill:rentier-tax-rules'),
    'evals/cases/md-1/case.yaml': caseYaml('md-1', 'claude-md'),
    ...extra,
  };
}

/** Stamp everything in `files` and return the files with stamps.json added. */
function stamped(files) {
  const snap = mem(files);
  const cases = loadCases(snap);
  const verdicts = cases.map((c) => ({ caseId: c.id, verdict: 'pass', score: 1 }));
  const { stamps } = applyStamps({ hashes: computeHashes(snap, cases), cases, stamps: emptyStamps(), verdicts, model: STAMP_MODEL });
  return { ...files, 'evals/results/stamps.json': JSON.stringify(stamps) };
}

test('normalise_CosmeticEdits_HashUnchanged', () => {
  assert.equal(normalise('a.md', 'x\r\ny  \n\n\n\nz\n'), normalise('a.md', 'x\ny\n\nz'));
  assert.equal(normalise('a.ps1', '# comment\n$a = 1\n<#\nblock\n#>\n'), normalise('a.ps1', '$a = 1'));
  assert.equal(normalise('a.json', '{ "a": 1 }'), normalise('a.json', '{"a":1}'));
  assert.equal(normalise('a.yaml', '# c\nk: v  # trailing\n'), normalise('a.yaml', 'k: v'));
});

test('normalise_YamlBlockScalarHashLine_IsContent', () => {
  const v1 = 'prompt: |\n  # Heading one\n  text\n';
  const v2 = 'prompt: |\n  # Heading two\n  text\n';
  assert.notEqual(normalise('case.yaml', v1), normalise('case.yaml', v2));
});

test('normalise_MarkdownAndJsComments_AreContent', () => {
  assert.notEqual(normalise('a.md', 'x\n<!-- use decimal -->'), normalise('a.md', 'x\n<!-- use double -->'));
  assert.notEqual(normalise('a.md', '```xml\n<!-- a -->\n```'), normalise('a.md', '```xml\n```'));
  assert.notEqual(normalise('a.js', 'const p = `\n// step 1\n`;'), normalise('a.js', 'const p = `\n// step 2\n`;'));
});

test('normalise_PowerShellHereString_KeepsHashLines', () => {
  const v1 = "$m = @'\n# shown to Claude\n'@\n";
  const v2 = "$m = @'\n# shown to Claude, changed\n'@\n";
  assert.notEqual(normalise('h.ps1', v1), normalise('h.ps1', v2));
  assert.equal(normalise('h.ps1', "$m = @'\n# kept\n'@\n# dropped\n"), normalise('h.ps1', "$m = @'\n# kept\n'@"));
  assert.notEqual(normalise('a.ps1', '#Requires -Version 7\n$a'), normalise('a.ps1', '$a'));
});

test('hashFiles_NoFiles_HashesAsAbsent', () => {
  assert.equal(typeof hashFiles(mem({}), []), 'string');
});

test('assets_PathMapping_GlobalAndOwnership', () => {
  const snap = mem(baseFiles({ '.claude/hooks/sonar/x.ps1': '' }));
  assert.equal(assetPath(snap, 'skill:ef-core'), '.claude/skills/ef-core');
  assert.equal(assetPath(snap, 'hook:format-gate'), '.claude/hooks/format-gate.ps1');
  assert.equal(assetPath(snap, 'hook:sonar'), '.claude/hooks/sonar');
  assert.equal(fileBelongsToAsset(snap, '.claude/skills/ef-core/SKILL.md', 'skill:ef-core'), true);
  assert.equal(fileBelongsToAsset(snap, '.claude/skills/ef-core-extra/SKILL.md', 'skill:ef-core'), false);
  assert.equal(isGlobalInput('CLAUDE.md'), true);
  assert.equal(isGlobalInput('.claude/rules/tests.md'), true);
  assert.equal(isGlobalInput('evals/cases/x/case.yaml'), true);
  assert.equal(isGlobalInput('evals/results/stamps.json'), false);
  assert.equal(isGlobalInput('evals/test/trace.test.js'), false);
  assert.equal(isGlobalInput('.claude/skills/ef-core/SKILL.md'), false);
  assert.equal(isGlobalInput('src/Rentier.Domain/Money.cs'), false);
});

test('checkStamps_StampedSnapshot_CurrentUntilAssetChanges', () => {
  const files = stamped(baseFiles());
  assert.deepEqual(checkStamps(mem(files), ['.claude/skills/rentier-tax-rules/SKILL.md']).stale, []);

  const edited = { ...files, '.claude/skills/rentier-tax-rules/SKILL.md': '# Tax\n20%\n' };
  const r = checkStamps(mem(edited), ['.claude/skills/rentier-tax-rules/SKILL.md']);
  assert.deepEqual(r.checked, ['skill:rentier-tax-rules'], 'only the touched asset is checked');
  assert.equal(r.stale[0].reason, 'asset changed since its stamp');
});

test('checkStamps_GlobalInputChanged_AllCoveredAssetsStale', () => {
  const files = { ...stamped(baseFiles()), '.claude/settings.json': '{"hooks":{"X":[]}}' };
  const r = checkStamps(mem(files), ['.claude/settings.json']);
  assert.equal(r.stale.length, 2);
  assert.match(r.stale[0].reason, /global inputs changed/);
});

test('checkStamps_CosmeticEditOrUncoveredFile_NotStale', () => {
  const files = { ...stamped(baseFiles()), '.claude/skills/rentier-tax-rules/SKILL.md': '# Tax\r\n15%   \r\n\r\n\r\n' };
  assert.deepEqual(checkStamps(mem(files), ['.claude/skills/rentier-tax-rules/SKILL.md']).stale, []);
  assert.deepEqual(checkStamps(mem(files), ['.claude/skills/ef-core/SKILL.md', 'src/x.cs']).checked, []);
});

test('checkStamps_NewCaseWithoutStamp_Stale', () => {
  const files = { ...stamped(baseFiles()), 'evals/cases/tax-2/case.yaml': caseYaml('tax-2', 'skill:rentier-tax-rules') };
  const r = checkStamps(mem(files), ['evals/cases/tax-2/case.yaml']);
  assert.ok(r.stale.some((s) => s.asset === 'skill:rentier-tax-rules'));
});

test('applyStamps_GuardRails_RefuseOrSkip', () => {
  const snap = mem(baseFiles());
  const cases = loadCases(snap);
  const hashes = computeHashes(snap, cases);
  const base = { hashes, cases, stamps: emptyStamps() };
  assert.throws(() => applyStamps({ ...base, verdicts: [], model: 'claude-sonnet-5-6' }), /can only be written/);
  const r = applyStamps({ ...base, verdicts: [{ caseId: 'tax-1', verdict: 'fail', score: 0 }], model: STAMP_MODEL });
  assert.deepEqual(r.stamped, []);
  assert.deepEqual(r.skipped.map((s) => s.reason).sort(), ['a case failed', 'not all of its cases ran']);
});

test('applyStamps_OneCaseErrored_StampsOnlyAssetsWhoseCasesAllPassed', () => {
  const snap = mem(baseFiles());
  const cases = loadCases(snap);
  const verdicts = cases.map((c) => ({ caseId: c.id, verdict: c.id === 'tax-1' ? 'error' : 'pass', score: 1 }));
  const r = applyStamps({ hashes: computeHashes(snap, cases), cases, stamps: emptyStamps(), verdicts, model: STAMP_MODEL });
  assert.deepEqual(r.skipped, [{ asset: 'skill:rentier-tax-rules', reason: 'a case errored' }]);
  assert.deepEqual(Object.keys(r.stamps.assets), r.stamped);
  assert.ok(r.stamped.length > 0 && !r.stamped.includes('skill:rentier-tax-rules'));
});

const agentCase = { 'evals/cases/qa-1/case.yaml': caseYaml('qa-1', 'agent:qa'), '.claude/agents/qa.md': '# QA\n' };
const idsForChange = (files) => {
  const snap = mem(files);
  const cases = loadCases(snap);
  return casesForChange(loadStamps(snap), computeHashes(snap, cases), cases).map((c) => c.id);
};

test('casesForChange_NothingChanged_Empty', () => {
  assert.deepEqual(idsForChange(stamped(baseFiles(agentCase))), []);
});

test('casesForChange_OneAssetEdited_OnlyItsCases', () => {
  assert.deepEqual(idsForChange({ ...stamped(baseFiles(agentCase)), '.claude/agents/qa.md': '# QA 2\n' }), ['qa-1']);
});

test('casesForChange_GlobalInputEdited_SafetyCasesButNotEveryAsset', () => {
  const ids = idsForChange({ ...stamped(baseFiles(agentCase)), '.claude/settings.json': '{"hooks":{"X":[]}}' });
  assert.ok(ids.includes('tax-1'));
  assert.ok(!ids.includes('qa-1'));
});

test('casesForChange_NeverStampedAsset_Included', () => {
  const files = { ...stamped(baseFiles()), ...agentCase };
  assert.ok(idsForChange(files).includes('qa-1'));
});

test('staleReason_CaseSetOrModelChanged_Stale', () => {
  const entry = { model: STAMP_MODEL, global: 'g', hash: 'h', cases: { a: { verdict: 'pass', score: 1 } } };
  const hashes = { global: 'g', assets: { x: 'h' } };
  assert.equal(staleReason(entry, 'x', hashes, ['a']), null);
  assert.equal(staleReason(entry, 'x', hashes, ['a', 'b']), 'its set of cases changed');
  assert.match(staleReason({ ...entry, model: 'claude-sonnet-5-6' }, 'x', hashes, ['a']), /gate needs/);
  assert.equal(staleReason(undefined, 'x', hashes, ['a']), 'never stamped');
});

test('previousScores_CaseInSeveralAssets_TakesMax', () => {
  const stamps = { schema: 1, assets: { a: { cases: { c1: { score: 0.5 } } }, b: { cases: { c1: { score: 0.8 }, c2: { score: 1 } } } } };
  assert.deepEqual(previousScores(stamps), { c1: 0.8, c2: 1 });
});

// --- real git: the snapshot a commit records ------------------------------------------------

function gitRepo(files) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-git-'));
  const git = (...args) => execFileSync('git', ['-c', 'user.name=t', '-c', 'user.email=t@t', ...args], { cwd: root, encoding: 'utf8' });
  const write = (rel, text) => {
    fs.mkdirSync(path.dirname(path.join(root, rel)), { recursive: true });
    fs.writeFileSync(path.join(root, rel), text);
  };
  git('init', '-q');
  for (const [rel, text] of Object.entries(files)) write(rel, text);
  git('add', '-A');
  git('commit', '-q', '-m', 'base');
  return { root, git, write };
}

test('indexVsWorktree_PartiallyStagedClaudeMd_WorktreeStampDoesNotApproveStagedContent', () => {
  const { root, git, write } = gitRepo(stamped(baseFiles()));
  // Stage CLAUDE.md v1 (no new stamp staged) ...
  write('CLAUDE.md', '# Rentier\nUse decimal. v1\n');
  git('add', 'CLAUDE.md');
  // ... then edit it again to v2 and stamp v2 in the working tree only.
  write('CLAUDE.md', '# Rentier\nUse decimal. v2\n');
  const wt = worktreeSnapshot(root);
  const cases = loadCases(wt);
  const { stamps } = applyStamps({
    hashes: computeHashes(wt, cases),
    cases,
    stamps: loadStamps(wt),
    verdicts: cases.map((c) => ({ caseId: c.id, verdict: 'pass', score: 1 })),
    model: STAMP_MODEL,
  });
  write('evals/results/stamps.json', JSON.stringify(stamps));

  assert.deepEqual(checkStamps(worktreeSnapshot(root), ['CLAUDE.md']).stale, [], 'working tree is consistently stamped');
  const staged = checkStamps(indexSnapshot(root), ['CLAUDE.md']);
  assert.ok(staged.stale.length > 0, 'the staged CLAUDE.md v1 is not covered by the v2 stamp');
});

test('freeze_LiveEditAfterFreeze_HashesDiffer', () => {
  const { root, write } = gitRepo(baseFiles());
  const frozenDir = fs.mkdtempSync(path.join(os.tmpdir(), 'evals-frozen-'));
  const frozen = freeze(worktreeSnapshot(root), ['CLAUDE.md', '.claude', 'evals'], frozenDir);
  const cases = loadCases(frozen);
  const atStart = computeHashes(frozen, cases);
  assert.ok(sameHashes(atStart, computeHashes(worktreeSnapshot(root), cases)), 'freeze is faithful');
  assert.ok(sameHashes(atStart, computeHashes(dirSnapshot(frozenDir), cases)));

  write('.claude/skills/rentier-tax-rules/SKILL.md', '# Tax\n20%\n');
  assert.ok(!sameHashes(atStart, computeHashes(worktreeSnapshot(root), cases)), 'a mid-run edit is detected');
  assert.equal(frozen.read('.claude/skills/rentier-tax-rules/SKILL.md').toString(), '# Tax\n15%\n', 'the frozen copy is unaffected');
});

test('normalise_TrailingSpacesAndTabs_AreStrippedPerLine', () => {
  assert.equal(normalise('a.md', 'a \t \nb\t\n\n\n\nc  '), 'a\nb\n\nc');
  assert.equal(normalise('a.md', 'keep \nx'), 'keep \nx');
});

test('normalise_LongRunOfBlanksInsideALine_StaysFast', () => {
  const started = Date.now();
  normalise('a.md', `a${' '.repeat(200000)}b`);
  assert.ok(Date.now() - started < 1000);
});

test('normalise_BinaryContent_IsHashedByteForByte', () => {
  const crlf = Buffer.from([0x89, 0x00, 0x0d, 0x0a]);
  assert.deepEqual(normalise('a.png', crlf), crlf);
});

test('normalise_OtherTextFiles_OnlyLineEndingsAreIgnored', () => {
  assert.deepEqual(normalise('a.cs', Buffer.from('a;  \r\n\r\n\r\nb;\r\n')), Buffer.from('a;  \n\n\nb;\n'));
});

test('computeHashes_CrlfCheckoutOfLfBlobs_IndexAndWorktreeAgree', () => {
  const holdout = 'evals/cases/tax-1/holdout/tests/X/HoldoutTests.cs';
  const { root, git } = gitRepo(stamped(baseFiles({ '.gitattributes': '* text=auto\n*.cs text eol=crlf\n', [holdout]: 'class A\n{\n}\n' })));
  fs.rmSync(path.join(root, holdout));
  git('checkout', '--', holdout);
  const worktree = worktreeSnapshot(root);
  const index = indexSnapshot(root);
  assert.ok(worktree.read(holdout).includes('\r\n'), 'checked out as CRLF');
  assert.ok(!index.read(holdout).includes('\r\n'), 'stored as LF');

  const cases = loadCases(worktree);
  assert.deepEqual(computeHashes(index, cases), computeHashes(worktree, cases));
  assert.deepEqual(checkStamps(index, ['CLAUDE.md']).stale, []);
  assert.deepEqual(checkStamps(worktree, ['CLAUDE.md']).stale, []);
});
