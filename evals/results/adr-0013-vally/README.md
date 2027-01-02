# Evidence for ADR 0013: Vally 0.23.0 spike

Inputs and per-run results behind [ADR 0013](../../../docs/adr/0013-claude-code-asset-evals.md),
run on 2026-12-31 on Linux with Sonnet 5.6 (`claude-sonnet-5-6`).

This folder is under `evals/results/` on purpose: the ported cases contain expected answers, and
eval fixtures never include `evals/`. It does not affect the eval stamps.

## Pinned inputs

| Input | Version |
|---|---|
| Our harness, cases, `CLAUDE.md` and `.claude/` | `fec32bbed2c9a102ee81632d41faa19e44d3d5d4` |
| `@microsoft/vally`, `@microsoft/vally-cli` | 0.23.0 |
| Source code each case runs on | the `commit` in its `case.yaml` (the same commit as `ref` in the Vally spec) |

Use that commit, not `main`: #353 later changed the harness and rewrote
`tax-knowledge-deadline-chain`.

## Results

`runs.csv` has one row for each of the 35 sessions. `phase` is:

- `counted`: in the comparison (30 sessions).
- `trial`: a first check that the setup worked, not counted (2).
- `excluded`: invalid "without" runs, because a porting mistake left the skill in place (3). They
  were repeated.

Our own grading rules gave the same result as Vally on all 16 Vally transcripts of the first three
cases. The code-change case was not regraded; it passed every run in both harnesses.

## Isolation

Neither harness fully hid the answers at the pinned commit:

| | Our harness at the pinned commit | Vally specs | Our harness since #353 |
|---|---|---|---|
| `evals/` in the fixture | kept | kept | removed |
| Git history, tax knowledge case | hidden | hidden | hidden |
| Git history, code-change case | reachable | reachable | hidden |

The two harnesses were equal in the spike, but both were weaker than ours is now. Two checks suggest
it did not affect the results:

- The fixture of both tax cases (`77cf2df`) is older than their expected answers and hidden tests, so
  its `evals/` does not contain them. They could only be reached through the git history.
- None of the 35 transcripts has a tool call or result that touches `evals/` or a hidden test. Two
  of our code-change sessions ran `git log --oneline | head -5`, which shows only commit titles.

The specs are kept as they ran. Before using them for a new comparison, make `overlay.cjs` delete
`evals/` from the fixture, and pass `--orphan` in the code-change case too.

## Files

- `vally/plugin/`: the Claude Code executor and the `rule-loaded` grader.
- `vally/overlay.cjs`: copies the assets under test into the fixture. Changed after the spike to find
  `git` with the harness's `resolveExecutable` (SonarCloud rule S4036); it does the same thing.
- `vally/cases/`: the four ported cases, and the with/without experiment for the tax knowledge case.

Raw transcripts are not included. They contain full session output and local paths.

## Run it again

The specs contain three placeholders: `__REPO__` (a checkout of the pinned commit), `__VALLY__` (the
folder where Vally is installed) and `__SPIKE__` (your copy of `vally/`). From the repository root,
in bash with GNU `sed`:

```bash
WORK=$(mktemp -d)
git worktree add --detach "$WORK/repo" fec32bbed2c9a102ee81632d41faa19e44d3d5d4
(cd "$WORK/repo/evals" && npm ci)
npm install --prefix "$WORK/vally" @microsoft/vally@0.23.0 @microsoft/vally-cli@0.23.0
cp -r evals/results/adr-0013-vally/vally "$WORK/spike"
grep -rl __ "$WORK/spike" | xargs sed -i \
  "s#__REPO__#$WORK/repo#g; s#__VALLY__#$WORK/vally#g; s#__SPIKE__#$WORK/spike#g"
mkdir "$WORK/spike/holdout"
cp "$WORK"/repo/evals/cases/tax-code-refactor-calculation/holdout/tests/Rentier.UnitTests/Eval/*.cs \
  "$WORK/spike/holdout/"

export VALLY_TELEMETRY_OPTOUT=1 RENTIER_EVALS="$WORK/repo/evals" SPIKE_RAW="$WORK/raw"
cd "$WORK/spike"
PLUGINS="--executor-plugin $WORK/spike/plugin --grader-plugin $WORK/spike/plugin"
VALLY="$WORK/vally/node_modules/.bin/vally"
for c in arch-routing-layer-placement rule-routing-domain-layer tax-code-refactor-calculation; do
  $VALLY eval -e "cases/$c.eval.yaml" --max-retries 0 --require-pass $PLUGINS --output-dir out
done
$VALLY experiment run cases/tax-knowledge-deadline-chain.experiment.yaml $PLUGINS --output-dir out

cd "$WORK/repo/evals"
node scripts/run.js --model claude-sonnet-5-6 --case \
  arch-routing-layer-placement,rule-routing-domain-layer,tax-knowledge-deadline-chain,tax-code-refactor-calculation
```

This starts real Claude sessions (30 for both harnesses). Model output varies, so expect different
per-run results. Remove the checkout afterwards with `git worktree remove --force "$WORK/repo"`.

To see the empty test filter pass, change `EvalHoldout` to `NoSuchTestAnywhere` in the `holdout`
grader of `tax-code-refactor-calculation.eval.yaml`.

## Code-size estimate

Run in the pinned checkout:

```bash
# What Vally could replace: 518 lines
wc -l evals/lib/{worktree,holdout,grade}.js evals/provider.js evals/promptfooconfig.yaml \
  evals/tests.js evals/assertions/grade.js
# What the executor still needs: 413 lines
wc -l evals/lib/{claude,trace,exec}.js evals/lib/hooks/log-instructions.js
```

The spike added 100 lines: 82 in the plugin and 18 in `overlay.cjs`.
