'use strict';
// promptfoo test generator: one test per (case, variant). EVALS_CASES (comma-separated ids)
// narrows the set; scripts/run.js sets it from --case.

const { loadCases, variantsOf } = require('./lib/cases');

module.exports = async function generateTests() {
  const only = (process.env.EVALS_CASES || '').split(',').map((s) => s.trim()).filter(Boolean);
  const cases = loadCases().filter((c) => only.length === 0 || only.includes(c.id));
  const unknown = only.filter((id) => !cases.some((c) => c.id === id));
  if (unknown.length) throw new Error(`Unknown case id(s): ${unknown.join(', ')}`);

  return cases.flatMap((c) =>
    variantsOf(c).map((variant) => ({
      description: `${c.id} [${variant}]`,
      vars: { caseId: c.id, variant, prompt: c.prompt },
      metadata: { caseId: c.id, variant, kind: c.kind },
      assert: [{ type: 'javascript', value: 'file://assertions/grade.js' }],
    })),
  );
};
