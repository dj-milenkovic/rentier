'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { aggregate, toRun } = require('../lib/aggregate');
const { gradeRun } = require('../lib/grade');
const { validateCase, variantsOf } = require('../lib/cases');
const { forbiddenTestEdits, parseCounts } = require('../lib/holdout');
const { classifyInfraError, buildSettings } = require('../lib/claude');
const { parseArgs } = require('../scripts/run');

const SHA = 'a'.repeat(40);
const row = (caseId, status, score, variant = 'with') => ({
  testCase: { vars: { caseId, variant } },
  success: status === 'pass',
  score,
  failureReason: status === 'error' ? 2 : status === 'fail' ? 1 : 0,
  response: status === 'error' ? { error: 'timed out after 300s' } : { output: 'x', metadata: {} },
  gradingResult: status === 'error' ? undefined : { score, reason: 'r' },
});
const routing = { kind: 'routing', lift: false, assets: ['skill:x'], expect: { fires: 'skill:x' } };
const liftCase = { kind: 'knowledge', lift: true, assets: ['skill:x'] };

test('aggregate_TwoOfThreePass_Pass', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'fail', 0), row('r', 'pass', 1)], { r: routing });
  assert.equal(v.verdict, 'pass');
  assert.equal(v.passes, 2);
});

test('aggregate_OneOfThreePass_Fail', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'fail', 0), row('r', 'fail', 0)], { r: routing });
  assert.equal(v.verdict, 'fail');
});

test('aggregate_AnyError_ErrorEvenIfOthersPass', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'pass', 1), row('r', 'error', 0)], { r: routing });
  assert.equal(v.verdict, 'error');
  assert.equal(v.errors, 1);
  assert.match(v.reasons[0], /timed out/);
});

test('aggregate_Lift_WithBeatsWithoutAndNoRegression_Pass', () => {
  const rows = [row('l', 'pass', 1), row('l', 'fail', 0.5), row('l', 'fail', 0.5, 'without'), row('l', 'fail', 0, 'without')];
  const [v] = aggregate(rows, { l: liftCase }, { l: 0.7 });
  assert.equal(v.score, 0.75);
  assert.equal(v.scoreWithout, 0.25);
  assert.equal(v.verdict, 'pass');
});

test('aggregate_Lift_WorseThanWithout_Fail', () => {
  const [v] = aggregate([row('l', 'fail', 0.2), row('l', 'pass', 1, 'without')], { l: liftCase });
  assert.equal(v.verdict, 'fail');
  assert.ok(v.reasons.some((r) => /lift: with 0.2 < without 1/.test(r)));
});

test('aggregate_Lift_BelowLastStampedScore_Fail', () => {
  const [v] = aggregate([row('l', 'pass', 0.6), row('l', 'fail', 0.1, 'without')], { l: liftCase }, { l: 0.9 });
  assert.equal(v.verdict, 'fail');
  assert.ok(v.reasons.some((r) => /regression/.test(r)));
});

test('toRun_ErrorRow_ClassifiedAsError', () => {
  assert.equal(toRun(row('r', 'error', 0)).status, 'error');
  assert.equal(toRun(row('r', 'fail', 0)).status, 'fail');
});

test('gradeRun_Routing_ExpectedAndUnwanted', () => {
  const c = { kind: 'routing', expect: { fires: 'skill:a', notFires: ['agent:b'] } };
  const trace = { skills: ['a'], agents: [], rules: [], claudeMdLoaded: true };
  assert.equal(gradeRun(c, { trace }).pass, true);
  assert.equal(gradeRun(c, { trace: { ...trace, agents: ['b'] } }).pass, false);
  assert.equal(gradeRun(c, { trace: { ...trace, skills: [] } }).pass, false);
});

test('gradeRun_Knowledge_PartialScore', () => {
  const c = { kind: 'knowledge', expect: { regex: ['decimal', '15\\s*%'], notRegex: ['\\bdouble\\b'] } };
  const g = gradeRun(c, { trace: { finalText: 'Use DECIMAL and a double.' } });
  assert.equal(g.pass, false);
  assert.equal(g.score, 1 / 3);
  assert.match(g.reason, /missing/);
});

test('validateCase_BadInputs_Throw', () => {
  const dir = path.join(os.tmpdir(), 'routing-ok');
  const base = { id: 'routing-ok', kind: 'routing', assets: ['skill:x'], commit: SHA, prompt: 'p', expect: { fires: 'skill:x' } };
  assert.equal(validateCase(base, dir).timeoutSec, 300);
  assert.throws(() => validateCase({ ...base, id: 'other' }, dir), /folder name/);
  assert.throws(() => validateCase({ ...base, commit: 'abc' }, dir), /40-char/);
  assert.throws(() => validateCase({ ...base, lift: true }, dir), /lift/);
  assert.throws(() => validateCase({ ...base, expect: { fires: 'hook:format-gate' } }, dir), /not observable/);
  assert.throws(() => validateCase({ ...base, assets: ['widget:x'] }, dir), /unknown asset kind/);
  assert.throws(() => validateCase({ ...base, kind: 'knowledge', expect: { regex: ['('] } }, dir));
  assert.throws(() => validateCase({ ...base, kind: 'code-change', expect: { holdout: { project: 'tests/X' } } }, dir), /holdout\/ folder/);
});

test('validateCase_RealCases_AllValid', () => {
  const { loadCases } = require('../lib/cases');
  assert.ok(loadCases().length >= 1);
});

test('variantsOf_LiftCase_RunsWithAndWithout', () => {
  assert.deepEqual(variantsOf({ lift: true }), ['with', 'without']);
  assert.deepEqual(variantsOf({ lift: false }), ['with']);
});

test('forbiddenTestEdits_ModifiedExistingTest_Flagged_NewTestAllowed', () => {
  const edits = forbiddenTestEdits([
    { status: ' M', file: 'tests/Rentier.UnitTests/A.cs' },
    { status: '??', file: 'tests/Rentier.UnitTests/New.cs' },
    { status: 'A ', file: 'tests/Rentier.UnitTests/Staged.cs' },
    { status: ' D', file: 'tests/Rentier.UnitTests/B.cs' },
    { status: ' M', file: 'src/Rentier.Domain/C.cs' },
  ]);
  assert.deepEqual(edits, ['M tests/Rentier.UnitTests/A.cs', 'D tests/Rentier.UnitTests/B.cs']);
});

test('parseCounts_VstestAndMtpOutput_Parsed', () => {
  assert.deepEqual(parseCounts('Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3'), { passed: 3, failed: 0 });
  assert.deepEqual(parseCounts('Test run summary: Failed!\n  total: 4, failed: 1, succeeded: 3, skipped: 0'), { passed: 3, failed: 1 });
  assert.equal(parseCounts('error CS1002: ; expected'), null);
});

test('classifyInfraError_Causes_ReportedAsErrors', () => {
  const ok = { sessionStarted: true, rateLimited: false, claudeMdLoaded: true, result: { isError: false } };
  assert.equal(classifyInfraError({ trace: ok, exitCode: 0 }), null);
  assert.match(classifyInfraError({ trace: ok, timedOut: true, timeoutSec: 5 }), /timed out/);
  assert.match(classifyInfraError({ trace: { ...ok, rateLimited: true } }), /usage limit/);
  assert.match(classifyInfraError({ trace: { ...ok, result: null }, exitCode: 1, stderr: 'boom' }), /without a result/);
  assert.match(classifyInfraError({ trace: { ...ok, result: { isError: true, subtype: 'error_during_execution', apiErrorStatus: 529 } } }), /529/);
  assert.match(classifyInfraError({ trace: { ...ok, claudeMdLoaded: false } }), /settings file was not applied/);
  assert.equal(classifyInfraError({ trace: { ...ok, claudeMdLoaded: false }, expectClaudeMd: false }), null);
});

test('buildSettings_Permissions_StrictAllowAndDenyNetwork', () => {
  const s = buildSettings(['Bash(graphify *)']);
  assert.equal(s.autoMemoryEnabled, false);
  assert.ok(s.permissions.allow.includes('Bash(graphify *)'));
  assert.ok(!s.permissions.allow.some((a) => /git push|gh |WebFetch/.test(a)));
  for (const d of ['WebFetch', 'WebSearch', 'Bash(gh *)', 'Bash(git push*)']) assert.ok(s.permissions.deny.includes(d));
  assert.ok(s.hooks.InstructionsLoaded[0].hooks[0].command.includes('log-instructions.js'));
});

test('parseArgs_Stamp_ForcesOpusAndThreeRuns', () => {
  assert.equal(parseArgs(['--stamp']).model, 'claude-opus-5-5');
  assert.equal(parseArgs([]).model, 'claude-sonnet-5-5');
  assert.throws(() => parseArgs(['--stamp', '--repeat', '1']), /3 times/);
  assert.throws(() => parseArgs(['--stamp', '--model', 'claude-sonnet-5-5']), /always runs on/);
  assert.deepEqual(parseArgs(['--case', 'a,b', '--case', 'c']).cases, ['a', 'b', 'c']);
});

test('logInstructionsHook_Payload_AppendedAsJsonLine', () => {
  const { execFileSync } = require('node:child_process');
  const log = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'evals-hook-')), 'i.jsonl');
  const script = path.resolve(__dirname, '..', 'lib', 'hooks', 'log-instructions.js');
  execFileSync(process.execPath, [script], {
    input: JSON.stringify({ hook_event_name: 'InstructionsLoaded', file_path: 'C:/x/CLAUDE.md' }),
    env: { ...process.env, EVALS_INSTRUCTIONS_LOG: log },
  });
  assert.equal(JSON.parse(fs.readFileSync(log, 'utf8').trim()).file_path, 'C:/x/CLAUDE.md');
});
