'use strict';
// Per-run grading. Pure: takes the case and what the run produced, returns
// { pass, score (0..1), reason }. Cross-run verdicts (2 of 3, lift) live in aggregate.js.

const { assetFired, describeFired } = require('./trace');

function gradeRouting(c, trace) {
  const fired = assetFired(trace, c.expect.fires);
  const unwanted = (c.expect.notFires || []).filter((a) => assetFired(trace, a));
  const pass = fired && unwanted.length === 0;
  let reason = fired ? `${c.expect.fires} fired` : `${c.expect.fires} did not fire`;
  if (unwanted.length) reason += `; unwanted: ${unwanted.join(', ')}`;
  return { pass, score: pass ? 1 : 0, reason: `${reason} (${describeFired(trace)})` };
}

/**
 * May the session end as soon as the expected asset fired? Not when the case also says what must
 * stay quiet: that is only known at the end.
 */
function decidedOnceFired(c) {
  return c.kind === 'routing' && !c.expect.notFires?.length;
}

/** `expect.noEdits`: a run that changed a file git tracks or would track fails, whatever else it did. */
function failOnEdits(c, grade, changes) {
  if (!c.expect.noEdits || changes.length === 0) return grade;
  const files = changes.map((x) => x.file).join(', ');
  return { pass: false, score: 0, reason: `${grade.reason}; edited files although the case allows none: ${files}` };
}

function gradeKnowledge(c, text) {
  const want = c.expect.regex.map((r) => ({ r, hit: new RegExp(r, 'i').test(text) }));
  const avoid = (c.expect.notRegex || []).map((r) => ({ r, hit: new RegExp(r, 'i').test(text) }));
  const good = want.filter((w) => w.hit).length + avoid.filter((a) => !a.hit).length;
  const total = want.length + avoid.length;
  const missing = want.filter((w) => !w.hit).map((w) => `missing /${w.r}/`);
  const wrong = avoid.filter((a) => a.hit).map((a) => `matched forbidden /${a.r}/`);
  const problems = [...missing, ...wrong];
  return {
    pass: problems.length === 0,
    score: good / total,
    reason: problems.length ? problems.join('; ') : `all ${want.length} expected patterns matched`,
  };
}

/**
 * @param {object} c  validated case
 * @param {object} run  { trace, holdout?, changes? }  holdout = result of holdout.gradeHoldout for code-change
 *   cases; changes = worktree.changedFiles(), needed when the case sets expect.noEdits
 */
function gradeRun(c, run) {
  switch (c.kind) {
    case 'routing':
      return failOnEdits(c, gradeRouting(c, run.trace), run.changes);
    case 'knowledge':
      return failOnEdits(c, gradeKnowledge(c, run.trace.finalText), run.changes);
    case 'code-change':
      return { pass: run.holdout.pass, score: run.holdout.score, reason: run.holdout.reason };
    default:
      throw new Error(`unknown case kind ${c.kind}`);
  }
}

module.exports = { decidedOnceFired, gradeRun, gradeRouting, gradeKnowledge };
