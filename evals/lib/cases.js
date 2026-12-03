'use strict';
// Case files: evals/cases/<id>/case.yaml (+ optional holdout/ for code-change cases).
// See docs/TESTING.md -> "Claude Code asset evals" for the schema.

const fs = require('node:fs');
const path = require('node:path');
const YAML = require('yaml');
const { CASES_DIR } = require('./paths');
const { parseAssetId } = require('./trace');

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

function validateCase(c, dir) {
  const where = `case '${path.basename(dir)}'`;
  const fail = (msg) => {
    throw new Error(`${where}: ${msg}`);
  };
  if (!c || typeof c !== 'object') fail('case.yaml is empty or not a mapping');
  if (c.id !== path.basename(dir)) fail(`id '${c.id}' must equal its folder name`);
  if (!KINDS.has(c.kind)) fail(`kind must be one of ${[...KINDS].join(', ')}`);
  if (!Array.isArray(c.assets) || c.assets.length === 0) fail('assets must list at least one asset id');
  c.assets.forEach((a) => validateAssetId(a, where));
  if (!/^[0-9a-f]{40}$/.test(String(c.commit || ''))) fail('commit must be a full 40-char commit SHA');
  if (typeof c.prompt !== 'string' || !c.prompt.trim()) fail('prompt is required');
  const expect = c.expect || fail('expect is required');

  if (c.kind === 'routing') {
    if (c.lift) fail('lift does not apply to routing cases');
    const fires = expect.fires || fail('routing cases need expect.fires');
    const { kind } = validateAssetId(fires, where);
    if (!ROUTABLE_KINDS.has(kind)) fail(`expect.fires: routing is not observable for '${kind}' assets`);
    (expect.notFires || []).forEach((a) => validateAssetId(a, where));
  }
  if (c.kind === 'knowledge') {
    if (!Array.isArray(expect.regex) || expect.regex.length === 0) fail('knowledge cases need expect.regex');
    [...expect.regex, ...(expect.notRegex || [])].forEach((r) => new RegExp(r, 'i'));
  }
  if (c.kind === 'code-change') {
    const h = expect.holdout || fail('code-change cases need expect.holdout');
    if (!h.project) fail('expect.holdout.project is required');
    if (!fs.existsSync(path.join(dir, 'holdout'))) fail('code-change cases need a holdout/ folder');
  }
  return {
    ...c,
    lift: Boolean(c.lift),
    timeoutSec: c.timeoutSec || DEFAULT_TIMEOUT_SEC[c.kind],
    extraAllow: c.extraAllow || [],
    dir,
  };
}

function loadCase(id, casesDir = CASES_DIR) {
  const dir = path.join(casesDir, id);
  const file = path.join(dir, 'case.yaml');
  if (!fs.existsSync(file)) throw new Error(`No case file at ${file}`);
  return validateCase(YAML.parse(fs.readFileSync(file, 'utf8')), dir);
}

function loadCases(casesDir = CASES_DIR) {
  if (!fs.existsSync(casesDir)) return [];
  return fs
    .readdirSync(casesDir, { withFileTypes: true })
    .filter((d) => d.isDirectory() && fs.existsSync(path.join(casesDir, d.name, 'case.yaml')))
    .map((d) => loadCase(d.name, casesDir))
    .sort((a, b) => a.id.localeCompare(b.id));
}

/** Variants a case runs in: "with" always; "without" (assets deleted) for lift cases. */
function variantsOf(c) {
  return c.lift ? ['with', 'without'] : ['with'];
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

module.exports = { loadCase, loadCases, validateCase, variantsOf, casesByAsset };
