'use strict';
// Per-run grading. Pure: takes the case and what the run produced, returns
// { pass, score (0..1), reason }. Cross-run verdicts (2 of 3, lift) live in aggregate.js.

const { assetFired } = require('./trace');

function gradeRouting(c, trace) {
  const fired = assetFired(trace, c.expect.fires);
  const unwanted = (c.expect.notFires || []).filter((a) => assetFired(trace, a));
  const pass = fired && unwanted.length === 0;
  const seen = `skills=[${trace.skills.join(', ')}] agents=[${trace.agents.join(', ')}] rules=[${trace.rules.join(', ')}]`;
  let reason = fired ? `${c.expect.fires} fired` : `${c.expect.fires} did not fire`;
  if (unwanted.length) reason += `; unwanted: ${unwanted.join(', ')}`;
  return { pass, score: pass ? 1 : 0, reason: `${reason} (${seen})` };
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
 * @param {object} run  { trace, holdout? }  holdout = result of holdout.gradeHoldout for code-change cases
 */
function gradeRun(c, run) {
  switch (c.kind) {
    case 'routing':
      return gradeRouting(c, run.trace);
    case 'knowledge':
      return gradeKnowledge(c, run.trace.finalText);
    case 'code-change':
      return { pass: run.holdout.pass, score: run.holdout.score, reason: run.holdout.reason };
    default:
      throw new Error(`unknown case kind ${c.kind}`);
  }
}

module.exports = { gradeRun, gradeRouting, gradeKnowledge };
