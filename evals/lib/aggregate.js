'use strict';
// Cross-run verdicts, from promptfoo's output rows.
//
//   any run errored                    -> "error" (says nothing about the asset; blocks stamping)
//   lift case                          -> pass iff mean(with) >= mean(without)
//                                          AND mean(with) >= the score stored with the last stamp
//   every other case                   -> pass iff at least 2 of 3 runs pass
//                                          (in general: passes / runs >= 2/3)

const PASS_RATIO = 2 / 3;

/** Normalise one promptfoo result row. */
function toRun(row) {
  const vars = (row.testCase && row.testCase.vars) || row.vars || {};
  const meta = (row.response && row.response.metadata) || {};
  const caseId = vars.caseId || meta.caseId;
  const variant = vars.variant || meta.variant || 'with';
  // promptfoo: failureReason 2 = ERROR (provider/infra), 1 = assertion failure.
  const isError = row.failureReason === 2 || Boolean(row.response && row.response.error) || (row.error && !row.gradingResult);
  return {
    caseId,
    variant,
    status: isError ? 'error' : row.success ? 'pass' : 'fail',
    score: isError ? 0 : Number(row.score ?? (row.gradingResult && row.gradingResult.score) ?? 0),
    reason: isError
      ? String((row.response && row.response.error) || row.error || 'error')
      : String((row.gradingResult && row.gradingResult.reason) || ''),
    runDir: meta.runDir || null,
  };
}

const mean = (xs) => (xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : 0);
const round = (x) => Math.round(x * 1000) / 1000;

/**
 * @param {object[]} rows  promptfoo `results.results`
 * @param {Map<string, object>|Record<string, object>} casesById  validated cases
 * @param {Record<string, number>} previousScores  caseId -> score stored with the last stamp
 */
function aggregate(rows, casesById, previousScores = {}) {
  const byId = casesById instanceof Map ? casesById : new Map(Object.entries(casesById));
  const runs = rows.map(toRun);
  const verdicts = [];
  for (const [caseId, c] of byId) {
    const mine = runs.filter((r) => r.caseId === caseId);
    if (mine.length === 0) continue;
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
      score: round(mean(withRuns.map((r) => r.score))),
      reasons: [...new Set(mine.filter((r) => r.status !== 'pass').map((r) => `[${r.variant}/${r.status}] ${r.reason}`))],
    };

    if (errors.length) {
      v.verdict = 'error';
    } else if (c.lift) {
      v.scoreWithout = round(mean(withoutRuns.map((r) => r.score)));
      v.previousScore = previousScores[caseId] ?? null;
      const beatsBaseline = withoutRuns.length > 0 && v.score >= v.scoreWithout;
      const noRegression = v.previousScore === null || v.score >= v.previousScore;
      v.verdict = beatsBaseline && noRegression ? 'pass' : 'fail';
      if (!withoutRuns.length) v.reasons.push('lift case has no "without" runs');
      else if (!beatsBaseline) v.reasons.push(`lift: with ${v.score} < without ${v.scoreWithout}`);
      if (!noRegression) v.reasons.push(`regression: ${v.score} < last stamped ${v.previousScore}`);
    } else {
      v.verdict = v.runs > 0 && passes / v.runs >= PASS_RATIO - 1e-9 ? 'pass' : 'fail';
    }
    verdicts.push(v);
  }
  return verdicts;
}

module.exports = { aggregate, toRun, PASS_RATIO };
