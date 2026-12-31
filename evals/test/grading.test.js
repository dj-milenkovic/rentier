'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { aggregate, toRun } = require('../lib/aggregate');
const { decidedOnceFired, gradeRun } = require('../lib/grade');
const { hidesHistory, runOrder, validateCase, variantsOf } = require('../lib/cases');
const { forbiddenTestEdits, parseCounts, scoreHoldout } = require('../lib/holdout');
const { classifyInfraError, buildArgs, buildSettings } = require('../lib/claude');
const { parseArgs, resumable, runLines, selectCases } = require('../scripts/run');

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
const R3 = { repeat: 3 };
const liftCase = { kind: 'knowledge', lift: true, assets: ['skill:x'] };

test('aggregate_TwoOfThreePass_Pass', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'fail', 0), row('r', 'pass', 1)], { r: routing }, {}, R3);
  assert.equal(v.verdict, 'pass');
  assert.equal(v.passes, 2);
});

test('aggregate_OneOfThreePass_Fail', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'fail', 0), row('r', 'fail', 0)], { r: routing }, {}, R3);
  assert.equal(v.verdict, 'fail');
});

test('aggregate_AnyError_ErrorEvenIfOthersPass', () => {
  const [v] = aggregate([row('r', 'pass', 1), row('r', 'pass', 1), row('r', 'error', 0)], { r: routing }, {}, R3);
  assert.equal(v.verdict, 'error');
  assert.equal(v.errors, 1);
  assert.match(v.reasons[0], /timed out/);
});

test('aggregate_MissingRows_ErrorNotPass', () => {
  // One passing row for two selected cases: neither may pass.
  const verdicts = aggregate([row('a', 'pass', 1)], { a: routing, b: routing }, {}, R3);
  assert.deepEqual(verdicts.map((v) => [v.caseId, v.verdict]), [['a', 'error'], ['b', 'error']]);
  assert.match(verdicts[0].reasons[0], /expected 3 "with" run\(s\), got 1/);
  assert.match(verdicts[1].reasons[0], /got 0/);
});

test('aggregate_LiftMissingWithoutRuns_Error', () => {
  const rows = [row('l', 'pass', 1), row('l', 'pass', 1), row('l', 'pass', 1)];
  const [v] = aggregate(rows, { l: liftCase }, {}, R3);
  assert.equal(v.verdict, 'error');
  assert.match(v.reasons[0], /"without" run\(s\), got 0/);
});

test('aggregate_NoRepeat_Throws', () => {
  assert.throws(() => aggregate([], { r: routing }), /repeat/);
});

test('aggregate_Lift_WithBeatsWithoutAndNoRegression_Pass', () => {
  const rows = [row('l', 'pass', 1), row('l', 'fail', 0.5), row('l', 'fail', 0.5, 'without'), row('l', 'fail', 0, 'without')];
  const [v] = aggregate(rows, { l: liftCase }, { l: 0.7 }, { repeat: 2 });
  assert.equal(v.score, 0.75);
  assert.equal(v.scoreWithout, 0.25);
  assert.equal(v.verdict, 'pass');
});

test('aggregate_Lift_WorseThanWithout_Fail', () => {
  const [v] = aggregate([row('l', 'fail', 0.2), row('l', 'pass', 1, 'without')], { l: liftCase }, {}, { repeat: 1 });
  assert.equal(v.verdict, 'fail');
  assert.ok(v.reasons.some((r) => /lift: with 0.2 < without 1/.test(r)));
});

test('aggregate_Lift_BelowLastStampedScore_Fail', () => {
  const [v] = aggregate([row('l', 'pass', 0.6), row('l', 'fail', 0.1, 'without')], { l: liftCase }, { l: 0.9 }, { repeat: 1 });
  assert.equal(v.verdict, 'fail');
  assert.ok(v.reasons.some((r) => /regression/.test(r)));
});

test('toRun_ErrorRow_ClassifiedAsError', () => {
  assert.equal(toRun(row('r', 'error', 0)).status, 'error');
  assert.equal(toRun(row('r', 'fail', 0)).status, 'fail');
});

test('runLines_PassedFailedAndErroredRuns_ListWhatFired', () => {
  const traced = (r, trace) => ({ ...r, response: { ...r.response, metadata: { trace } } });
  const rows = [
    traced(row('r', 'pass', 1), { skills: ['a', 'b'], agents: ['qa'], rules: ['tests'] }),
    traced(row('r', 'fail', 0), { skills: [], agents: [], rules: [] }),
    row('r', 'error', 0),
  ];
  const [v] = aggregate(rows, { r: routing }, {}, R3);
  assert.deepEqual(runLines(v), [
    '[with/pass] skills=[a, b] agents=[qa] rules=[tests]',
    '[with/fail] skills=[] agents=[] rules=[]',
    '[with/error] no trace',
  ]);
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
  const id = 'routing-ok';
  const base = { id, kind: 'routing', assets: ['skill:x'], commit: SHA, prompt: 'p', expect: { fires: 'skill:x' } };
  assert.equal(validateCase(base, id).timeoutSec, 300);
  assert.throws(() => validateCase({ ...base, id: 'other' }, id), /folder name/);
  assert.throws(() => validateCase({ ...base, commit: 'abc' }, id), /40-char/);
  assert.throws(() => validateCase({ ...base, lift: true }, id), /lift/);
  assert.throws(() => validateCase({ ...base, expect: { fires: 'hook:format-gate' } }, id), /not observable/);
  assert.throws(() => validateCase({ ...base, assets: ['widget:x'] }, id), /unknown asset kind/);
  assert.throws(() => validateCase({ ...base, kind: 'knowledge', expect: { regex: ['('] } }, id));
  const cc = { ...base, kind: 'code-change', expect: { holdout: { project: 'tests/X' } } };
  assert.throws(() => validateCase(cc, id), /holdout\/ folder/);
  assert.equal(validateCase(cc, id, { hasHoldout: true }).timeoutSec, 900);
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

test('scoreHoldout_RunnerProblems_NeverFullCredit', () => {
  const ok = 'Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3';
  assert.deepEqual(scoreHoldout({ code: 0, out: ok, timedOut: false, spawnError: null }, []), { pass: true, score: 1, reason: 'holdout: 3/3 passed' });
  // Passing counts printed, then a timeout or a non-zero exit: score 0, not 1.
  assert.equal(scoreHoldout({ code: null, out: ok, timedOut: true, spawnError: null }, []).score, 0);
  const crashed = scoreHoldout({ code: 1, out: ok, timedOut: false, spawnError: null }, []);
  assert.equal(crashed.pass, false);
  assert.equal(crashed.score, 0);
  assert.match(crashed.reason, /exited 1 although no test failed/);
  // Real failures keep partial credit.
  const partial = scoreHoldout({ code: 1, out: 'Failed!  - Failed:     1, Passed:     3, Skipped:     0, Total:     4', timedOut: false, spawnError: null }, []);
  assert.equal(partial.pass, false);
  assert.equal(partial.score, 0.75);
  // Could not start dotnet: infra error. Edited tests: 0. Build failure: 0.
  assert.match(scoreHoldout({ code: null, out: '', timedOut: false, spawnError: 'ENOENT' }, []).infraError, /could not start/);
  assert.equal(scoreHoldout({ code: 0, out: ok, timedOut: false, spawnError: null }, ['M tests/A.cs']).score, 0);
  assert.equal(scoreHoldout({ code: 1, out: 'error CS1002', timedOut: false, spawnError: null }, []).score, 0);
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
  assert.equal(classifyInfraError({ trace: { ...ok, result: null }, stoppedEarly: true }), null);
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
  assert.equal(parseArgs(['--stamp']).model, 'claude-opus-5-6');
  assert.equal(parseArgs([]).model, 'claude-sonnet-5-6');
  assert.throws(() => parseArgs(['--stamp', '--repeat', '1']), /3 times/);
  assert.throws(() => parseArgs(['--stamp', '--model', 'claude-sonnet-5-6']), /always runs on/);
  assert.deepEqual(parseArgs(['--case', 'a,b', '--case', 'c']).cases, ['a', 'b', 'c']);
});

test('parseArgs_CaseSelectors_AreExclusiveAndResumeNeedsStamp', () => {
  assert.equal(parseArgs(['--stamp', '--resume']).resume, true);
  assert.equal(parseArgs(['--max-wait', '300']).maxWait, 300);
  assert.throws(() => parseArgs(['--resume']), /finishes a stamp run/);
  assert.throws(() => parseArgs(['--stamp', '--resume', '--changed']), /use one of them/);
  assert.throws(() => parseArgs(['--case', 'a', '--changed']), /use one of them/);
  assert.throws(() => parseArgs(['--max-wait', 'soon']), /minutes/);
});

test('resumable_InterruptedStampRun_OnlyErroredCasesRunAgain', () => {
  const hashes = { global: 'g', assets: {} };
  const verdicts = [{ caseId: 'a', verdict: 'pass' }, { caseId: 'b', verdict: 'error' }, { caseId: 'c', verdict: 'fail' }];
  const earlier = resumable({ model: 'm', hashes, verdicts }, { model: 'm', hashes });
  const cases = ['a', 'b', 'c', 'd'].map((id) => ({ id }));
  assert.deepEqual(selectCases({ cases: [], resume: true }, { cases, earlier }).map((c) => c.id), ['b']);
});

test('resumable_NoRunOrOtherInputsOrModel_Throws', () => {
  const hashes = { global: 'g', assets: {} };
  assert.throws(() => resumable(null, { model: 'm', hashes }), /nothing to resume/);
  assert.throws(() => resumable({ model: 'm', hashes, verdicts: [] }, { model: 'm', hashes: { ...hashes, global: 'x' } }), /cannot resume/);
  assert.throws(() => resumable({ model: 'm', hashes, verdicts: [] }, { model: 'n', hashes }), /cannot resume/);
});

test('gradeRun_NoEdits_ChangedFileFailsTheRun', () => {
  const c = { kind: 'routing', expect: { fires: 'agent:planner', noEdits: true } };
  const trace = { skills: [], agents: ['planner'], rules: [] };
  assert.equal(gradeRun(c, { trace, changes: [] }).pass, true);
  const g = gradeRun(c, { trace, changes: [{ status: ' M', file: 'src/A.cs' }] });
  assert.equal(g.pass, false);
  assert.match(g.reason, /src\/A\.cs/);
});

test('decidedOnceFired_OnlyRoutingWithoutNotFires', () => {
  assert.equal(decidedOnceFired({ kind: 'routing', expect: { fires: 'agent:qa' } }), true);
  assert.equal(decidedOnceFired({ kind: 'routing', expect: { fires: 'agent:qa', notFires: ['skill:x'] } }), false);
  assert.equal(decidedOnceFired({ kind: 'knowledge', expect: { regex: ['x'] } }), false);
});

test('validateCase_RunAs_NeedsItsAgentAsAssetAndNoLift', () => {
  const base = { id: 'x', kind: 'knowledge', assets: ['agent:qa'], runAs: 'qa', commit: SHA, prompt: 'p', expect: { regex: ['a'] } };
  assert.equal(validateCase(base, 'x').runAs, 'qa');
  assert.throws(() => validateCase({ ...base, assets: ['agent:planner'] }, 'x'), /in assets/);
  assert.throws(() => validateCase({ ...base, lift: true }, 'x'), /lift/);
  assert.throws(() => validateCase({ ...base, runAs: '--model x' }, 'x'), /name of an agent/);
});

test('buildArgs_RunAs_StartsTheSessionAsThatAgent', () => {
  const args = { model: 'm', settingsFile: 's', mcpFile: 'c' };
  assert.deepEqual(buildArgs({ ...args, runAs: 'qa' }).slice(-2), ['--agent', 'qa']);
  assert.ok(!buildArgs(args).includes('--agent'));
});

test('runOrder_TaxCases_RunFirst', () => {
  const cases = [{ id: 'a', assets: ['agent:qa'] }, { id: 't', assets: ['skill:rentier-tax-rules'] }, { id: 'z', assets: ['claude-md'] }];
  assert.deepEqual(runOrder(cases).map((c) => c.id), ['t', 'a', 'z']);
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

test('hidesHistory_LiftOrCodeChange_True', () => {
  assert.equal(hidesHistory({ kind: 'knowledge', lift: true }), true);
  assert.equal(hidesHistory({ kind: 'code-change', lift: false }), true);
  assert.equal(hidesHistory({ kind: 'routing', lift: false }), false);
});
