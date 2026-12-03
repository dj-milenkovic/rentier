'use strict';
// evals/results/stamps.json: proof that an asset, exactly as committed, passed its cases.
//
// {
//   "schema": 1,
//   "assets": {
//     "skill:rentier-tax-rules": {
//       "hash": "<normalised hash of the asset's files>",
//       "global": "<normalised hash of the global inputs at stamp time>",
//       "model": "claude-opus-5-5",
//       "stampedAt": "2026-12-03T10:00:00.000Z",
//       "cases": { "<case id>": { "verdict": "pass", "score": 1 } }
//     }
//   }
// }
//
// A stamp is current only if the asset hash, the global hash, the stamp model and the set of
// cases covering the asset all still match. Stamps are written only by `npm run stamp`, which
// runs the cases on STAMP_MODEL, and only when the whole run had zero errors.

const fs = require('node:fs');
const { STAMPS_FILE } = require('./paths');
const { assetFiles, globalFiles, fileBelongsToAsset, isGlobalInput } = require('./assets');
const { hashFiles } = require('./hash');
const { casesByAsset } = require('./cases');

const STAMP_MODEL = 'claude-opus-5-5';
const SCHEMA = 1;

function emptyStamps() {
  return { schema: SCHEMA, assets: {} };
}

function loadStamps(file = STAMPS_FILE) {
  if (!fs.existsSync(file)) return emptyStamps();
  const parsed = JSON.parse(fs.readFileSync(file, 'utf8'));
  if (parsed.schema !== SCHEMA) throw new Error(`${file}: unsupported schema ${parsed.schema} (expected ${SCHEMA})`);
  return parsed;
}

function writeStamps(stamps, file = STAMPS_FILE) {
  const sorted = { schema: SCHEMA, assets: {} };
  for (const k of Object.keys(stamps.assets).sort()) sorted.assets[k] = stamps.assets[k];
  fs.writeFileSync(file, JSON.stringify(sorted, null, 2) + '\n');
}

function computeHashes(repoRoot, cases) {
  const assets = {};
  for (const asset of casesByAsset(cases).keys()) assets[asset] = hashFiles(repoRoot, assetFiles(repoRoot, asset));
  return { global: hashFiles(repoRoot, globalFiles(repoRoot)), assets };
}

/** Why `asset`'s stamp is not current, or null when it is. */
function staleReason(entry, asset, hashes, caseIds) {
  if (!entry) return 'never stamped';
  if (entry.model !== STAMP_MODEL) return `stamped with ${entry.model}, gate needs ${STAMP_MODEL}`;
  if (entry.global !== hashes.global) return 'global inputs changed (CLAUDE.md, settings.json, rules, hooks or the eval harness/cases)';
  if (entry.hash !== hashes.assets[asset]) return 'asset changed since its stamp';
  const stamped = Object.keys(entry.cases || {}).sort();
  const now = [...caseIds].sort();
  if (stamped.join('\n') !== now.join('\n')) return 'its set of cases changed';
  if (Object.values(entry.cases).some((c) => c.verdict !== 'pass')) return 'a case did not pass';
  return null;
}

/**
 * Which assets a change touches and whether their stamps are current.
 * @param {string[]} changed  repo-relative paths changed in the working tree / index
 * @returns {{ checked: string[], stale: { asset: string, reason: string }[] }}
 */
function checkStamps(repoRoot, cases, stamps, changed) {
  const byAsset = casesByAsset(cases);
  const hashes = computeHashes(repoRoot, cases);
  const globalTouched = changed.some(isGlobalInput);
  const checked = [...byAsset.keys()].filter(
    (asset) => globalTouched || changed.some((f) => fileBelongsToAsset(repoRoot, f, asset)),
  );
  const stale = checked
    .map((asset) => ({ asset, reason: staleReason(stamps.assets[asset], asset, hashes, byAsset.get(asset)) }))
    .filter((s) => s.reason);
  return { checked, stale };
}

/**
 * Stamp every asset whose cases ALL ran and passed in this run. Returns the new stamps object
 * and the assets that could not be stamped (with why).
 */
function applyStamps({ repoRoot, cases, stamps, verdicts, model, now = new Date() }) {
  if (model !== STAMP_MODEL) throw new Error(`stamps can only be written by a ${STAMP_MODEL} run (this run: ${model})`);
  if (verdicts.some((v) => v.verdict === 'error')) throw new Error('the run had errors; no stamps written');
  const hashes = computeHashes(repoRoot, cases);
  const byCase = new Map(verdicts.map((v) => [v.caseId, v]));
  const next = { schema: SCHEMA, assets: { ...stamps.assets } };
  const stamped = [];
  const skipped = [];
  for (const [asset, caseIds] of casesByAsset(cases)) {
    const results = caseIds.map((id) => byCase.get(id));
    if (results.some((r) => !r)) {
      skipped.push({ asset, reason: 'not all of its cases ran' });
      continue;
    }
    if (results.some((r) => r.verdict !== 'pass')) {
      skipped.push({ asset, reason: 'a case failed' });
      continue;
    }
    next.assets[asset] = {
      hash: hashes.assets[asset],
      global: hashes.global,
      model,
      stampedAt: now.toISOString(),
      cases: Object.fromEntries(results.map((r) => [r.caseId, { verdict: r.verdict, score: r.score }])),
    };
    stamped.push(asset);
  }
  return { stamps: next, stamped, skipped };
}

/** caseId -> score from the last stamp, for lift regression checks. */
function previousScores(stamps) {
  const out = {};
  for (const entry of Object.values(stamps.assets)) {
    for (const [id, c] of Object.entries(entry.cases || {})) out[id] = Math.max(out[id] ?? 0, c.score);
  }
  return out;
}

module.exports = {
  STAMP_MODEL,
  loadStamps,
  writeStamps,
  emptyStamps,
  computeHashes,
  staleReason,
  checkStamps,
  applyStamps,
  previousScores,
};
