'use strict';
// Asset ids and the files behind them, resolved against a snapshot (see snapshot.js).
//
//   skill:<name>  .claude/skills/<name>/        (whole directory)
//   rule:<name>   .claude/rules/<name>.md
//   agent:<name>  .claude/agents/<name>.md
//   hook:<name>   .claude/hooks/<name>/ if that directory exists, else .claude/hooks/<name>.ps1
//   claude-md     CLAUDE.md
//
// GLOBAL inputs change every run's environment or grading, so a change to any of them
// invalidates every stamp: CLAUDE.md, .claude/settings.json, .claude/rules/**, .claude/hooks/**,
// and the eval harness itself (case files, provider, graders, lockfile).

const { parseAssetId } = require('./trace');
const { filesUnder } = require('./snapshot');

const GLOBAL_PATHS = ['CLAUDE.md', '.claude/settings.json', '.claude/rules', '.claude/hooks', 'evals'];
const STAMPS_PATH = 'evals/results/stamps.json';

// Parts of evals/ that do not affect a run or its grade: outputs, local installs, the harness's
// own unit tests, and prose.
function isExcludedFromGlobal(rel) {
  return (
    /^evals\/(results|node_modules|test|\.promptfoo)(\/|$)/.test(rel) ||
    /^evals\/.*\.md$/.test(rel) ||
    rel === 'evals/.gitignore'
  );
}

/** Repo-relative path (file or directory) that holds the asset. */
function assetPath(snapshot, asset) {
  const { kind, name } = parseAssetId(asset);
  switch (kind) {
    case 'skill':
      return `.claude/skills/${name}`;
    case 'rule':
      return `.claude/rules/${name}.md`;
    case 'agent':
      return `.claude/agents/${name}.md`;
    case 'hook': {
      const dir = `.claude/hooks/${name}`;
      return snapshot.files.some((f) => f.startsWith(`${dir}/`)) ? dir : `${dir}.ps1`;
    }
    case 'claude-md':
      return 'CLAUDE.md';
    default:
      throw new Error(`Unknown asset kind '${kind}' in '${asset}'`);
  }
}

function assetFiles(snapshot, asset) {
  return filesUnder(snapshot, assetPath(snapshot, asset));
}

function globalFiles(snapshot) {
  return GLOBAL_PATHS.flatMap((p) => filesUnder(snapshot, p)).filter((f) => !isExcludedFromGlobal(f));
}

/** Does repo-relative `file` belong to `asset`? */
function fileBelongsToAsset(snapshot, file, asset) {
  const p = assetPath(snapshot, asset);
  return file === p || file.startsWith(`${p}/`);
}

function isGlobalInput(file) {
  if (isExcludedFromGlobal(file)) return false;
  return GLOBAL_PATHS.some((p) => file === p || file.startsWith(`${p}/`));
}

module.exports = {
  assetPath,
  assetFiles,
  globalFiles,
  fileBelongsToAsset,
  isGlobalInput,
  GLOBAL_PATHS,
  STAMPS_PATH,
};
