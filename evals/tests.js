'use strict';
// promptfoo test generator: one test per (case, variant). EVALS_CASES (comma-separated ids)
// narrows the set; scripts/run.js sets it from --case. Cases come from the eval's frozen input
// snapshot when run.js provides one.

const { loadCases, runOrder, variantsOf } = require('./lib/cases');
const { dirSnapshot, worktreeSnapshot } = require('./lib/snapshot');
const { REPO_ROOT, INPUT_DIR_ENV } = require('./lib/paths');

module.exports = async function generateTests() {
  const only = (process.env.EVALS_CASES || '').split(',').map((s) => s.trim()).filter(Boolean);
  const inputs = process.env[INPUT_DIR_ENV] ? dirSnapshot(process.env[INPUT_DIR_ENV]) : worktreeSnapshot(REPO_ROOT);
  const cases = loadCases(inputs).filter((c) => only.length === 0 || only.includes(c.id));
  const unknown = only.filter((id) => !cases.some((c) => c.id === id));
  if (unknown.length) throw new Error(`Unknown case id(s): ${unknown.join(', ')}`);

  return runOrder(cases).flatMap((c) =>
    variantsOf(c).map((variant) => ({
      description: `${c.id} [${variant}]`,
      vars: { caseId: c.id, variant, prompt: c.prompt },
      metadata: { caseId: c.id, variant, kind: c.kind },
      assert: [{ type: 'javascript', value: 'file://assertions/grade.js' }],
    })),
  );
};
