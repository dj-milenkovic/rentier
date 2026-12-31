'use strict';
// evals/results/stamps.json: proof that an asset, exactly as committed, passed its cases.
//
// {
//   "schema": 1,
//   "assets": {
//     "skill:rentier-tax-rules": {
//       "hash": "<normalised hash of the asset's files>",
//       "global": "<normalised hash of the global inputs at stamp time>",
//       "model": "claude-opus-5-6",
//       "stampedAt": "2026-12-03T10:00:00.000Z",
//       "cases": { "<case id>": { "verdict": "pass", "score": 1 } }
//     }
//   }
// }
//
// A stamp is current only if the asset hash, the global hash, the stamp model and the set of
// cases covering the asset all still match. Checking reads the cases, the stamps file and the
// assets from ONE snapshot (see snapshot.js). Stamping records the hashes of the frozen input
// copy the runs actually used, never the live checkout as it is when the runs end.

const fs = require('node:fs');
const { STAMPS_FILE } = require('./paths');
const { assetFiles, globalFiles, fileBelongsToAsset, isGlobalInput, STAMPS_PATH } = require('./assets');
const { hashFiles } = require('./hash');
const { byCodeUnit } = require('./compare');
const { SAFETY_CRITICAL_ASSETS, casesByAsset, loadCases } = require('./cases');

const STAMP_MODEL = 'claude-opus-5-6';
const SCHEMA = 1;

function emptyStamps() {
  return { schema: SCHEMA, assets: {} };
}

function parseStamps(text, where) {
  const parsed = JSON.parse(text);
  if (parsed.schema !== SCHEMA) throw new Error(`${where}: unsupported schema ${parsed.schema} (expected ${SCHEMA})`);
  return parsed;
}

/** stamps.json as it is in the snapshot (empty if the snapshot has none). */
function loadStamps(snapshot) {
  if (!snapshot.has(STAMPS_PATH)) return emptyStamps();
  return parseStamps(snapshot.read(STAMPS_PATH).toString('utf8'), STAMPS_PATH);
}

function writeStamps(stamps, file = STAMPS_FILE) {
  const sorted = { schema: SCHEMA, assets: {} };
  for (const k of Object.keys(stamps.assets).sort(byCodeUnit)) sorted.assets[k] = stamps.assets[k];
  fs.writeFileSync(file, JSON.stringify(sorted, null, 2) + '\n');
}

function computeHashes(snapshot, cases) {
  const assets = {};
  for (const asset of casesByAsset(cases).keys()) assets[asset] = hashFiles(snapshot, assetFiles(snapshot, asset));
  return { global: hashFiles(snapshot, globalFiles(snapshot)), assets };
}

function sameHashes(a, b) {
  return JSON.stringify(a) === JSON.stringify(b);
}

/** Why `asset`'s stamp is not current, or null when it is. */
function staleReason(entry, asset, hashes, caseIds) {
  if (!entry) return 'never stamped';
  if (entry.model !== STAMP_MODEL) return `stamped with ${entry.model}, gate needs ${STAMP_MODEL}`;
  if (entry.global !== hashes.global) return 'global inputs changed (CLAUDE.md, settings.json, rules, hooks or the eval harness/cases)';
  if (entry.hash !== hashes.assets[asset]) return 'asset changed since its stamp';
  const stamped = Object.keys(entry.cases || {}).sort(byCodeUnit);
  const now = [...caseIds].sort(byCodeUnit);
  if (stamped.join('\n') !== now.join('\n')) return 'its set of cases changed';
  if (Object.values(entry.cases).some((c) => c.verdict !== 'pass')) return 'a case did not pass';
  return null;
}

/**
 * Within one snapshot: which eval-covered assets do `changed` paths touch, and are their stamps
 * current? Cases, stamps.json and asset contents are all read from `snapshot`.
 * @param {object} snapshot  see snapshot.js
 * @param {string[]} changed  repo-relative paths this commit changes (relative to HEAD)
 * @returns {{ checked: string[], stale: { asset: string, reason: string }[] }}
 */
function checkStamps(snapshot, changed) {
  const cases = loadCases(snapshot);
  const stamps = loadStamps(snapshot);
  const byAsset = casesByAsset(cases);
  const hashes = computeHashes(snapshot, cases);
  const globalTouched = changed.some(isGlobalInput);
  const checked = [...byAsset.keys()].filter(
    (asset) => globalTouched || changed.some((f) => fileBelongsToAsset(snapshot, f, asset)),
  );
  const stale = checked
    .map((asset) => ({ asset, reason: staleReason(stamps.assets[asset], asset, hashes, byAsset.get(asset)) }))
    .filter((s) => s.reason);
  return { checked, stale };
}

/**
 * Stamp every asset whose cases ALL ran and passed in this run. A case that errored (usage limit,
 * timeout) leaves only its own assets unstamped: it says nothing about the others.
 * @param {object} args.hashes  computeHashes() of the frozen inputs the runs used
 * @returns {{ stamps, stamped: string[], skipped: { asset, reason }[] }}
 */
function applyStamps({ hashes, cases, stamps, verdicts, model, now = new Date() }) {
  if (model !== STAMP_MODEL) throw new Error(`stamps can only be written by a ${STAMP_MODEL} run (this run: ${model})`);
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
    if (results.some((r) => r.verdict === 'error')) {
      skipped.push({ asset, reason: 'a case errored' });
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

/**
 * The cases to run for a typical change: those of every asset that itself changed since its stamp
 * (or has none) and, when a global input or the stamp model changed, those of the safety-critical
 * assets and CLAUDE.md. Whole assets only, because an asset is stamped from all of its cases.
 * @returns {object[]} a subset of `cases`, empty when every stamp is current
 */
function casesForChange(stamps, hashes, cases) {
  const byAsset = casesByAsset(cases);
  const wanted = new Set();
  for (const [asset, caseIds] of byAsset) {
    const entry = stamps.assets[asset];
    const sharedInputsChanged = Boolean(entry) && (entry.global !== hashes.global || entry.model !== STAMP_MODEL);
    const ownReason = entry && staleReason({ ...entry, global: hashes.global, model: STAMP_MODEL }, asset, hashes, caseIds);
    const alwaysCovered = SAFETY_CRITICAL_ASSETS.has(asset) || asset === 'claude-md';
    if (!entry || ownReason || (sharedInputsChanged && alwaysCovered)) caseIds.forEach((id) => wanted.add(id));
  }
  return cases.filter((c) => wanted.has(c.id));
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
  parseStamps,
  writeStamps,
  emptyStamps,
  computeHashes,
  sameHashes,
  staleReason,
  checkStamps,
  applyStamps,
  casesForChange,
  previousScores,
};
