'use strict';
// The provider already graded the run (holdout tests must run before its worktree is removed),
// so this assertion only reports that grade to promptfoo.

module.exports = function gradeAssertion(_output, context) {
  const grade = context.metadata?.grade;
  if (!grade) return { pass: false, score: 0, reason: 'provider returned no grade' };
  return { pass: grade.pass, score: grade.score, reason: grade.reason };
};
