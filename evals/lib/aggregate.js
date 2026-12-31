'use strict';
// Cross-run verdicts, from promptfoo's output rows.
//
//   a variant has != `repeat` rows     -> "error" (missing runs must never count as passing)
//   any run errored                    -> "error" (says nothing about the asset; its assets are not stamped)
//   lift case                          -> pass iff mean(with) >= mean(without)
//                                          AND mean(with) >= the score stored with the last stamp
//   every other case                   -> pass iff at least 2 of 3 runs pass
//                                          (in general: passes / runs >= 2/3)

const { variantsOf } = require('./cases');
const { describeFired } = require('./trace');

const PASS_RATIO = 2 / 3;

/** Normalise one promptfoo result row. */
function toRun(row) {
  const vars = row.testCase?.vars || row.vars || {};
  const meta = row.response?.metadata || {};
  const caseId = vars.caseId || meta.caseId;
  const variant = vars.variant || meta.variant || 'with';
  // promptfoo: failureReason 2 = ERROR (provider/infra), 1 = assertion failure.
  const isError = row.failureReason === 2 || Boolean(row.response?.error) || (row.error && !row.gradingResult);
  return {
    caseId,
    variant,
    status: runStatus(row, isError),
    score: isError ? 0 : Number(row.score ?? row.gradingResult?.score ?? 0),
    reason: isError ? String(row.response?.error || row.error || 'error') : String(row.gradingResult?.reason || ''),
    fired: meta.trace ? describeFired(meta.trace) : null,
    runDir: meta.runDir || null,
    durationMs: Number(meta.durationMs) || 0,
  };
}

function runStatus(row, isError) {
  if (isError) return 'error';
  return row.success ? 'pass' : 'fail';
}

const mean = (xs) => (xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : 0);
const round = (x) => Math.round(x * 1000) / 1000;

/** One message per variant of `c` whose number of runs is not the requested `repeat`. */
function missingRunReasons(c, mine, repeat) {
  return variantsOf(c)
    .map((variant) => ({ variant, got: mine.filter((r) => r.variant === variant).length }))
    .filter((x) => x.got !== repeat)
    .map((x) => `expected ${repeat} "${x.variant}" run(s), got ${x.got}`);
}

/** A lift case passes iff "with" scores at least as well as "without" and has not regressed since the last stamp. */
function applyLiftVerdict(v, withoutRuns, previousScore) {
  v.scoreWithout = round(mean(withoutRuns.map((r) => r.score)));
  v.previousScore = previousScore ?? null;
  const beatsBaseline = withoutRuns.length > 0 && v.score >= v.scoreWithout;
  const noRegression = v.previousScore === null || v.score >= v.previousScore;
  v.verdict = beatsBaseline && noRegression ? 'pass' : 'fail';
  if (!withoutRuns.length) v.reasons.push('lift case has no "without" runs');
  else if (!beatsBaseline) v.reasons.push(`lift: with ${v.score} < without ${v.scoreWithout}`);
  if (!noRegression) v.reasons.push(`regression: ${v.score} < last stamped ${v.previousScore}`);
}

/** The verdict for one case, from the runs (`mine`) that belong to it. */
function caseVerdict(caseId, c, mine, previousScores, repeat) {
  const missing = missingRunReasons(c, mine, repeat);
  const withRuns = mine.filter((r) => r.variant === 'with');
  const withoutRuns = mine.filter((r) => r.variant === 'without');
  const errors = mine.filter((r) => r.status === 'error');
  const passes = withRuns.filter((r) => r.status === 'pass').length;
  const v = {
    caseId,
    kind: c.kind,
    lift: c.lift,
    assets: c.assets,
    runs: withRuns.length,
    passes,
    errors: errors.length,
    minutes: Math.round(mine.reduce((sum, r) => sum + r.durationMs, 0) / 6000) / 10,
    score: round(mean(withRuns.map((r) => r.score))),
    fired: mine.map(({ variant, status, fired }) => ({ variant, status, fired })),
    reasons: [
      ...missing,
      ...new Set(mine.filter((r) => r.status !== 'pass').map((r) => `[${r.variant}/${r.status}] ${r.reason}`)),
    ],
  };

  if (missing.length || errors.length) v.verdict = 'error';
  else if (c.lift) applyLiftVerdict(v, withoutRuns, previousScores[caseId]);
  else v.verdict = v.runs > 0 && passes / v.runs >= PASS_RATIO - 1e-9 ? 'pass' : 'fail';
  return v;
}

/**
 * One verdict for EVERY case in `casesById` (the selected cases), including cases with no rows.
 * @param {object[]} rows  promptfoo `results.results`
 * @param {Map<string, object>|Record<string, object>} casesById  validated cases that were selected
 * @param {Record<string, number>} previousScores  caseId -> score stored with the last stamp
 * @param {{ repeat: number }} opts  runs requested per case and variant
 */
function aggregate(rows, casesById, previousScores = {}, { repeat } = {}) {
  if (!Number.isInteger(repeat) || repeat < 1) throw new Error('aggregate needs the requested repeat count');
  const byId = casesById instanceof Map ? casesById : new Map(Object.entries(casesById));
  const runs = rows.map(toRun);
  return [...byId].map(([caseId, c]) =>
    caseVerdict(caseId, c, runs.filter((r) => r.caseId === caseId), previousScores, repeat),
  );
}

module.exports = { aggregate, toRun, PASS_RATIO };
