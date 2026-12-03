#!/usr/bin/env node
'use strict';
// Run the eval cases through promptfoo, aggregate per-case verdicts, optionally write stamps.
//
//   npm run eval                          all cases, Sonnet, 3 runs each
//   npm run eval -- --case smoke-x        one case (comma-separate for several)
//   npm run eval -- --repeat 1            quick iteration while authoring a case
//   npm run stamp                         all cases on Opus, 3 runs, write stamps.json on success
//
// Exit code: 0 all cases pass, 1 a case failed, 2 a run errored (infra), 3 bad usage/harness error.

const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { EVALS_DIR, REPO_ROOT, RAW_RESULTS_FILE, RESULTS_DIR } = require('../lib/paths');
const { loadCases } = require('../lib/cases');
const { aggregate } = require('../lib/aggregate');
const { STAMP_MODEL, loadStamps, writeStamps, applyStamps, previousScores } = require('../lib/stamps');

const EVERYDAY_MODEL = 'claude-sonnet-5-5';
const STAMP_REPEAT = 3;

function parseArgs(argv) {
  const opts = { cases: [], repeat: STAMP_REPEAT, jobs: 2, model: null, stamp: false };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    const next = () => {
      if (i + 1 >= argv.length) throw new Error(`${a} needs a value`);
      return argv[++i];
    };
    if (a === '--case') opts.cases.push(...next().split(',').map((s) => s.trim()).filter(Boolean));
    else if (a === '--repeat') opts.repeat = Number(next());
    else if (a === '--jobs' || a === '-j') opts.jobs = Number(next());
    else if (a === '--model') opts.model = next();
    else if (a === '--stamp') opts.stamp = true;
    else throw new Error(`unknown argument ${a}`);
  }
  if (!Number.isInteger(opts.repeat) || opts.repeat < 1) throw new Error('--repeat must be a positive integer');
  if (!Number.isInteger(opts.jobs) || opts.jobs < 1) throw new Error('--jobs must be a positive integer');
  if (opts.stamp) {
    if (opts.model && opts.model !== STAMP_MODEL) throw new Error(`--stamp always runs on ${STAMP_MODEL}`);
    if (opts.repeat !== STAMP_REPEAT) throw new Error(`--stamp always runs ${STAMP_REPEAT} times per case`);
    opts.model = STAMP_MODEL;
  }
  opts.model = opts.model || EVERYDAY_MODEL;
  return opts;
}

function runPromptfoo(opts) {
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
        EVALS_CASES: opts.cases.join(','),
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

function printSummary(verdicts) {
  const icon = { pass: 'PASS ', fail: 'FAIL ', error: 'ERROR' };
  console.log('\nCase verdicts');
  for (const v of verdicts) {
    const lift = v.lift ? ` with=${v.score} without=${v.scoreWithout}${v.previousScore != null ? ` last=${v.previousScore}` : ''}` : '';
    console.log(`  ${icon[v.verdict]} ${v.caseId}  (${v.passes}/${v.runs} runs passed, ${v.errors} errors, score ${v.score}${lift})`);
    for (const r of v.reasons) console.log(`         ${r}`);
  }
}

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  const cases = loadCases();
  if (cases.length === 0) throw new Error('no cases under evals/cases');
  const selected = opts.cases.length ? cases.filter((c) => opts.cases.includes(c.id)) : cases;
  const unknown = opts.cases.filter((id) => !cases.some((c) => c.id === id));
  if (unknown.length) throw new Error(`unknown case id(s): ${unknown.join(', ')}`);

  console.log(`Running ${selected.length} case(s) x ${opts.repeat} on ${opts.model}${opts.stamp ? ' (stamping)' : ''}`);
  const pfCode = await runPromptfoo(opts);
  if (!fs.existsSync(RAW_RESULTS_FILE)) throw new Error(`promptfoo exited ${pfCode} without writing ${RAW_RESULTS_FILE}`);

  const raw = JSON.parse(fs.readFileSync(RAW_RESULTS_FILE, 'utf8'));
  const stamps = loadStamps();
  const verdicts = aggregate(raw.results.results, new Map(selected.map((c) => [c.id, c])), previousScores(stamps));
  fs.writeFileSync(path.join(RESULTS_DIR, 'raw', 'summary.json'), JSON.stringify({ model: opts.model, repeat: opts.repeat, verdicts }, null, 2));
  printSummary(verdicts);

  const hasError = verdicts.some((v) => v.verdict === 'error');
  const hasFail = verdicts.some((v) => v.verdict === 'fail');

  if (opts.stamp) {
    if (hasError) {
      console.log('\nNo stamps written: at least one run errored (infra). Re-run when the cause is fixed.');
    } else {
      const result = applyStamps({ repoRoot: REPO_ROOT, cases, stamps, verdicts, model: opts.model });
      writeStamps(result.stamps);
      console.log(`\nStamped: ${result.stamped.join(', ') || '(none)'}`);
      for (const s of result.skipped) console.log(`Not stamped: ${s.asset} - ${s.reason}`);
      console.log('Commit evals/results/stamps.json together with the asset change.');
    }
  }
  return hasError ? 2 : hasFail ? 1 : 0;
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

module.exports = { parseArgs };
