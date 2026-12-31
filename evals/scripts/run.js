#!/usr/bin/env node
'use strict';
// Run the eval cases through promptfoo, aggregate per-case verdicts, optionally write stamps.
//
//   npm run eval                          all cases, Sonnet, 3 runs each
//   npm run eval -- --case smoke-x        one case (comma-separate for several)
//   npm run eval -- --repeat 1            quick iteration while authoring a case
//   npm run stamp                         all cases on Opus, 3 runs, stamp each asset whose cases all pass
//   npm run stamp -- --changed            only what a typical change needs (see casesForChange)
//   npm run stamp -- --resume             finish an interrupted stamp run: only the cases that errored
//   npm run stamp -- --max-wait 300       wait up to 300 min for a usage limit to reset (default 10)
//
// The eval works from a FROZEN copy of its inputs (CLAUDE.md, .claude/, evals/) taken at start:
// every run overlays its config from that copy and reads its case from it, and a stamp records
// that copy's hashes. If the live inputs no longer match it when the runs end, no stamp is
// written, so an edit made during a run can never be stamped with results from older content.
//
// Exit code: 0 all cases pass, 1 a case failed, 2 a run errored (infra), 3 bad usage/harness error.

const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { EVALS_DIR, REPO_ROOT, RAW_RESULTS_FILE, RESULTS_DIR, WORKTREE_ROOT, INPUT_DIR_ENV, MAX_WAIT_ENV } = require('../lib/paths');
const { loadCases } = require('../lib/cases');
const { aggregate } = require('../lib/aggregate');
const { missingCommits, removeLeftovers, tempName } = require('../lib/worktree');
const { worktreeSnapshot, freeze } = require('../lib/snapshot');
const {
  STAMP_MODEL,
  loadStamps,
  writeStamps,
  applyStamps,
  casesForChange,
  previousScores,
  computeHashes,
  sameHashes,
} = require('../lib/stamps');

const INPUT_PATHS = ['CLAUDE.md', '.claude', 'evals'];

const EVERYDAY_MODEL = 'claude-sonnet-5-6';
const STAMP_REPEAT = 3;
const DEFAULT_MAX_WAIT_MIN = 10;
const STAMP_RUN_FILE = path.join(RESULTS_DIR, 'raw', 'stamp-run.json');

function takeValue(args, flag) {
  if (args.length === 0) throw new Error(`${flag} needs a value`);
  return args.shift();
}

/** Apply one option to `opts`; `args` holds what follows it, so a value-taking option can consume its value. */
function applyOption(opts, flag, args) {
  switch (flag) {
    case '--case':
      opts.cases.push(...takeValue(args, flag).split(',').map((s) => s.trim()).filter(Boolean));
      break;
    case '--repeat':
      opts.repeat = Number(takeValue(args, flag));
      break;
    case '--jobs':
    case '-j':
      opts.jobs = Number(takeValue(args, flag));
      break;
    case '--model':
      opts.model = takeValue(args, flag);
      break;
    case '--max-wait':
      opts.maxWait = Number(takeValue(args, flag));
      break;
    case '--stamp':
      opts.stamp = true;
      break;
    case '--changed':
      opts.changed = true;
      break;
    case '--resume':
      opts.resume = true;
      break;
    default:
      throw new Error(`unknown argument ${flag}`);
  }
}

/** Reject impossible combinations and settle the model (a stamp run is always on STAMP_MODEL). */
function finalizeOptions(opts) {
  if (!Number.isInteger(opts.repeat) || opts.repeat < 1) throw new Error('--repeat must be a positive integer');
  if (!Number.isInteger(opts.jobs) || opts.jobs < 1) throw new Error('--jobs must be a positive integer');
  if (!Number.isFinite(opts.maxWait) || opts.maxWait < 0) throw new Error('--max-wait must be a number of minutes');
  if (opts.resume && !opts.stamp) throw new Error('--resume finishes a stamp run: use `npm run stamp -- --resume`');
  if ([opts.cases.length > 0, opts.changed, opts.resume].filter(Boolean).length > 1) {
    throw new Error('--case, --changed and --resume each choose the cases; use one of them');
  }
  if (opts.stamp) {
    if (opts.model && opts.model !== STAMP_MODEL) throw new Error(`--stamp always runs on ${STAMP_MODEL}`);
    if (opts.repeat !== STAMP_REPEAT) throw new Error(`--stamp always runs ${STAMP_REPEAT} times per case`);
    opts.model = STAMP_MODEL;
  }
  opts.model = opts.model || EVERYDAY_MODEL;
  return opts;
}

function parseArgs(argv) {
  const opts = { cases: [], repeat: STAMP_REPEAT, jobs: 2, model: null, stamp: false, changed: false, resume: false, maxWait: DEFAULT_MAX_WAIT_MIN };
  const args = [...argv];
  while (args.length > 0) applyOption(opts, args.shift(), args);
  return finalizeOptions(opts);
}

function runPromptfoo(opts, selected, inputDir) {
  const pkg = JSON.parse(fs.readFileSync(path.join(EVALS_DIR, 'node_modules', 'promptfoo', 'package.json'), 'utf8'));
  const entry = path.join(EVALS_DIR, 'node_modules', 'promptfoo', pkg.bin.promptfoo);
  fs.mkdirSync(path.dirname(RAW_RESULTS_FILE), { recursive: true });
  fs.rmSync(RAW_RESULTS_FILE, { force: true });
  const args = [
    entry,
    'eval',
    '-c',
    'promptfooconfig.yaml',
    '--repeat',
    String(opts.repeat),
    '-j',
    String(opts.jobs),
    '--no-cache',
    '--no-progress-bar',
    '-o',
    RAW_RESULTS_FILE,
  ];
  return new Promise((resolve, reject) => {
    const child = spawn(process.execPath, args, {
      cwd: EVALS_DIR,
      stdio: 'inherit',
      env: {
        ...process.env,
        EVALS_MODEL: opts.model,
        EVALS_CASES: selected.map((c) => c.id).join(','),
        [INPUT_DIR_ENV]: inputDir,
        [MAX_WAIT_ENV]: String(opts.maxWait),
        // Keep promptfoo local and quiet: no telemetry, no update checks, state inside evals/.
        PROMPTFOO_DISABLE_TELEMETRY: '1',
        PROMPTFOO_DISABLE_UPDATE: '1',
        PROMPTFOO_CONFIG_DIR: path.join(EVALS_DIR, '.promptfoo'),
      },
    });
    child.on('error', reject);
    child.on('close', (code) => resolve(code));
  });
}

function liftSuffix(v) {
  if (!v.lift) return '';
  const last = v.previousScore == null ? '' : ` last=${v.previousScore}`;
  return ` with=${v.score} without=${v.scoreWithout}${last}`;
}

/** One line per run, pass or fail: which skills, agents and rules fired, so over-triggering shows. */
function runLines(v) {
  return v.fired.map((r) => `[${r.variant}/${r.status}] ${r.fired ?? 'no trace'}`);
}

function printSummary(verdicts) {
  const icon = { pass: 'PASS ', fail: 'FAIL ', error: 'ERROR' };
  console.log('\nCase verdicts');
  for (const v of verdicts) {
    console.log(`  ${icon[v.verdict]} ${v.caseId}  (${v.passes}/${v.runs} runs passed, ${v.errors} errors, ${v.minutes} min, score ${v.score}${liftSuffix(v)})`);
    for (const line of runLines(v)) console.log(`         ${line}`);
    for (const r of v.reasons) console.log(`         ${r}`);
  }
  const minutes = verdicts.reduce((sum, v) => sum + v.minutes, 0);
  console.log(`  ${verdicts.length} case(s), ${minutes.toFixed(1)} min of Claude time`);
}

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  const leftovers = removeLeftovers();
  if (leftovers.length) console.log(`Removed ${leftovers.length} folder(s) left over from earlier evals`);
  const inputDir = path.join(WORKTREE_ROOT, tempName('inputs'));
  const inputs = freeze(worktreeSnapshot(REPO_ROOT), INPUT_PATHS, inputDir);
  try {
    return await evaluate(opts, inputs, inputDir);
  } finally {
    fs.rmSync(inputDir, { recursive: true, force: true });
  }
}

async function evaluate(opts, inputs, inputDir) {
  const cases = loadCases(inputs);
  if (cases.length === 0) throw new Error('no cases under evals/cases');
  const hashesAtStart = computeHashes(inputs, cases);
  const stampsAtStart = loadStamps(inputs);
  const earlier = opts.resume ? resumable(readStampRun(), { hashes: hashesAtStart, model: opts.model }) : [];
  const selected = selectCases(opts, { cases, hashes: hashesAtStart, stamps: stampsAtStart, earlier });
  if (selected.length === 0) {
    console.log(opts.resume ? 'Nothing to resume: no case errored in the last stamp run.' : 'Every stamp is current; nothing to run.');
    return 0;
  }
  const missing = missingCommits(selected.map((c) => c.commit));
  if (missing.length) {
    throw new Error(`fixture commit(s) not in this clone: ${missing.join(', ')}; run \`git fetch --unshallow\` (or \`git fetch --all\`), or pin the case to a commit on main`);
  }

  console.log(`Running ${selected.length} case(s) x ${opts.repeat} on ${opts.model}${opts.stamp ? ' (stamping)' : ''}`);
  const pfCode = await runPromptfoo(opts, selected, inputDir);
  if (!fs.existsSync(RAW_RESULTS_FILE)) throw new Error(`promptfoo exited ${pfCode} without writing ${RAW_RESULTS_FILE}`);

  const raw = JSON.parse(fs.readFileSync(RAW_RESULTS_FILE, 'utf8'));
  const fresh = aggregate(
    raw.results.results,
    new Map(selected.map((c) => [c.id, c])),
    previousScores(stampsAtStart),
    { repeat: opts.repeat },
  );
  const verdicts = [...earlier.filter((v) => v.verdict !== 'error'), ...fresh];
  fs.writeFileSync(path.join(RESULTS_DIR, 'raw', 'summary.json'), JSON.stringify({ model: opts.model, repeat: opts.repeat, verdicts }, null, 2));
  printSummary(verdicts);

  if (opts.stamp) {
    fs.writeFileSync(STAMP_RUN_FILE, JSON.stringify({ model: opts.model, hashes: hashesAtStart, verdicts }, null, 2));
    const override = stampRun({ cases, hashesAtStart, verdicts, model: opts.model });
    if (override !== null) return override;
  }
  return exitCodeFor(verdicts);
}

function selectCases(opts, { cases, hashes, stamps, earlier }) {
  if (opts.changed) return casesForChange(stamps, hashes, cases);
  if (opts.resume) return cases.filter((c) => earlier.some((v) => v.caseId === c.id && v.verdict === 'error'));
  const unknown = opts.cases.filter((id) => !cases.some((c) => c.id === id));
  if (unknown.length) throw new Error(`unknown case id(s): ${unknown.join(', ')}`);
  return opts.cases.length ? cases.filter((c) => opts.cases.includes(c.id)) : cases;
}

function readStampRun() {
  return fs.existsSync(STAMP_RUN_FILE) ? JSON.parse(fs.readFileSync(STAMP_RUN_FILE, 'utf8')) : null;
}

/**
 * The verdicts of an interrupted stamp run, for merging with a repeat of the cases that errored.
 * Only errors are repeated: a case that failed stays failed until something is changed.
 * Throws when there is no such run, or it judged other content or used another model.
 */
function resumable(run, { hashes, model }) {
  if (!run) throw new Error('nothing to resume: no stamp run found, use `npm run stamp`');
  if (run.model !== model || !sameHashes(run.hashes, hashes)) {
    throw new Error('cannot resume: CLAUDE.md, .claude/ or evals/ changed since that stamp run, use `npm run stamp`');
  }
  return run.verdicts;
}

/** 2 when a case errored (infra), 1 when one failed, else 0. */
function exitCodeFor(verdicts) {
  if (verdicts.some((v) => v.verdict === 'error')) return 2;
  return verdicts.some((v) => v.verdict === 'fail') ? 1 : 0;
}

/**
 * Write stamps for the assets whose cases all passed, unless the run cannot be trusted.
 * @returns {number|null} an exit code that replaces the verdict-based one, or null to keep it
 */
function stampRun({ cases, hashesAtStart, verdicts, model }) {
  const live = worktreeSnapshot(REPO_ROOT);
  if (!sameHashes(computeHashes(live, cases), hashesAtStart)) {
    console.log('\nNo stamps written: CLAUDE.md, .claude/ or evals/ changed while the eval ran, so these results');
    console.log('describe older content. Re-run `npm run stamp` on the final content.');
    return 2;
  }
  const result = applyStamps({ hashes: hashesAtStart, cases, stamps: loadStamps(live), verdicts, model });
  writeStamps(result.stamps);
  console.log(`\nStamped: ${result.stamped.join(', ') || '(none)'}`);
  for (const s of result.skipped) console.log(`Not stamped: ${s.asset} - ${s.reason}`);
  if (verdicts.some((v) => v.verdict === 'error')) {
    console.log('Some cases errored. Once the cause is fixed, and without editing any input in between, run only those:');
    console.log('  npm run stamp -- --resume');
  }
  console.log('Commit evals/results/stamps.json together with the asset change.');
  return null;
}

if (require.main === module) {
  main().then(
    (code) => process.exit(code),
    (err) => {
      console.error(`evals: ${err.message}`);
      process.exit(3);
    },
  );
}

module.exports = { parseArgs, resumable, runLines, selectCases };
