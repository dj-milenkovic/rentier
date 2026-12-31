'use strict';
// Case files: evals/cases/<id>/case.yaml (+ optional holdout/ for code-change cases), read from
// a snapshot (see snapshot.js). See docs/TESTING.md -> "Claude Code asset evals" for the schema.

const path = require('node:path');
const YAML = require('yaml');
const { REPO_ROOT } = require('./paths');
const { parseAssetId } = require('./trace');
const { worktreeSnapshot } = require('./snapshot');
const { byCodeUnit } = require('./compare');

const CASES_PREFIX = 'evals/cases';
const KINDS = new Set(['routing', 'knowledge', 'code-change']);
const ASSET_KINDS = new Set(['skill', 'rule', 'agent', 'hook', 'claude-md']);
const ROUTABLE_KINDS = new Set(['skill', 'rule', 'agent', 'claude-md']);
const DEFAULT_TIMEOUT_SEC = { routing: 300, knowledge: 300, 'code-change': 900 };

function validateAssetId(asset, where) {
  const { kind, name } = parseAssetId(asset);
  if (!ASSET_KINDS.has(kind)) throw new Error(`${where}: unknown asset kind in '${asset}'`);
  if (kind !== 'claude-md' && !name) throw new Error(`${where}: asset '${asset}' needs a name (kind:name)`);
  return { kind, name };
}

function validateRouting(c, expect, { where, fail }) {
  if (c.lift) fail('lift does not apply to routing cases');
  const fires = expect.fires || fail('routing cases need expect.fires');
  const { kind } = validateAssetId(fires, where);
  if (!ROUTABLE_KINDS.has(kind)) fail(`expect.fires: routing is not observable for '${kind}' assets`);
  (expect.notFires || []).forEach((a) => validateAssetId(a, where));
}

function validateKnowledge(_c, expect, { fail }) {
  if (!Array.isArray(expect.regex) || expect.regex.length === 0) fail('knowledge cases need expect.regex');
  [...expect.regex, ...(expect.notRegex || [])].forEach((r) => new RegExp(r, 'i'));
}

function validateCodeChange(_c, expect, { fail, hasHoldout }) {
  const h = expect.holdout || fail('code-change cases need expect.holdout');
  if (!h.project) fail('expect.holdout.project is required');
  if (!hasHoldout) fail('code-change cases need a holdout/ folder');
}

/** The agent a case runs as shapes every run of it, so an edit to that agent must make the case stale. */
function validateRunAs(c, fail) {
  if (typeof c.runAs !== 'string' || !/^[\w-]+$/.test(c.runAs)) fail('runAs must be the name of an agent');
  if (!c.assets.includes(`agent:${c.runAs}`)) fail(`runAs: '${c.runAs}' needs 'agent:${c.runAs}' in assets`);
  if (c.lift) fail('runAs does not combine with lift: the "without" variant would have no agent to run as');
}

const KIND_VALIDATORS = {
  routing: validateRouting,
  knowledge: validateKnowledge,
  'code-change': validateCodeChange,
};

/** The case with its defaults filled in. */
function withDefaults(c, dir) {
  return {
    ...c,
    lift: Boolean(c.lift),
    timeoutSec: c.timeoutSec || DEFAULT_TIMEOUT_SEC[c.kind],
    extraAllow: c.extraAllow || [],
    runAs: c.runAs || null,
    dir,
  };
}

/**
 * @param {object} c  parsed case.yaml
 * @param {string} id  the case's folder name
 * @param {{ hasHoldout?: boolean, dir?: string|null }} opts
 */
function validateCase(c, id, { hasHoldout = false, dir = null } = {}) {
  const where = `case '${id}'`;
  const fail = (msg) => {
    throw new Error(`${where}: ${msg}`);
  };
  if (!c || typeof c !== 'object') fail('case.yaml is empty or not a mapping');
  if (c.id !== id) fail(`id '${c.id}' must equal its folder name`);
  if (!KINDS.has(c.kind)) fail(`kind must be one of ${[...KINDS].join(', ')}`);
  if (!Array.isArray(c.assets) || c.assets.length === 0) fail('assets must list at least one asset id');
  c.assets.forEach((a) => validateAssetId(a, where));
  if (!/^[0-9a-f]{40}$/.test(String(c.commit || ''))) fail('commit must be a full 40-char commit SHA');
  if (typeof c.prompt !== 'string' || !c.prompt.trim()) fail('prompt is required');
  const expect = c.expect || fail('expect is required');

  KIND_VALIDATORS[c.kind](c, expect, { where, fail, hasHoldout });
  if (expect.noEdits && c.kind === 'code-change') fail('expect.noEdits does not apply to code-change cases');
  if (c.runAs !== undefined) validateRunAs(c, fail);
  return withDefaults(c, dir);
}

/** Every case in the snapshot (default: the live working tree), sorted by id. */
function loadCases(snapshot = worktreeSnapshot(REPO_ROOT)) {
  const ids = new Set();
  for (const f of snapshot.files) {
    const m = new RegExp(String.raw`^${CASES_PREFIX}/([^/]+)/case\.yaml$`).exec(f);
    if (m) ids.add(m[1]);
  }
  return [...ids].sort(byCodeUnit).map((id) => {
    const rel = `${CASES_PREFIX}/${id}/case.yaml`;
    return validateCase(YAML.parse(snapshot.read(rel).toString('utf8')), id, {
      hasHoldout: snapshot.files.some((f) => f.startsWith(`${CASES_PREFIX}/${id}/holdout/`)),
      dir: snapshot.root ? path.join(snapshot.root, CASES_PREFIX, id) : null,
    });
  });
}

function loadCase(id, snapshot) {
  const c = loadCases(snapshot).find((x) => x.id === id);
  if (!c) throw new Error(`No case '${id}'`);
  return c;
}

/** Variants a case runs in: "with" always; "without" (assets deleted) for lift cases. */
function variantsOf(c) {
  return c.lift ? ['with', 'without'] : ['with'];
}

/**
 * Must the run not see the source repository's git history? It would give a lift case the removed
 * asset, and a code-change case its own hidden tests.
 */
function hidesHistory(c) {
  return c.lift || c.kind === 'code-change';
}

/** asset id -> ids of the cases that cover it */
function casesByAsset(cases) {
  const map = new Map();
  for (const c of cases) {
    for (const a of c.assets) {
      if (!map.has(a)) map.set(a, []);
      map.get(a).push(c.id);
    }
  }
  return map;
}

// A usage limit cuts off whatever runs last, so the cases that guard filed amounts run first.
const SAFETY_CRITICAL_ASSETS = new Set(['skill:rentier-tax-rules']);

/** The cases in run order: safety-critical first, otherwise unchanged. */
function runOrder(cases) {
  const isCritical = (c) => c.assets.some((a) => SAFETY_CRITICAL_ASSETS.has(a));
  return [...cases.filter(isCritical), ...cases.filter((c) => !isCritical(c))];
}

module.exports = { SAFETY_CRITICAL_ASSETS, runOrder, loadCase, loadCases, validateCase, variantsOf, hidesHistory, casesByAsset, CASES_PREFIX };
