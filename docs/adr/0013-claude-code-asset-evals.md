# 0013. Keep the promptfoo eval harness instead of Microsoft Vally

| | |
|---|---|
| Status | Accepted |
| Decision | We keep our own eval harness in `evals/` and do not adopt Microsoft Vally, in whole or in part. |
| Proposed date | 2026-12-31 |
| Decision date | 2026-12-31 |
| Deciders | dj-milenkovic |
| Proposed by | dj-milenkovic, drafted with Claude Code |
| Source | [#312](https://github.com/dj-milenkovic/rentier/issues/312) |
| Evidence | [`evals/results/adr-0013-vally/`](../../evals/results/adr-0013-vally/README.md) |

## Context

`evals/` tests the Claude Code assets (skills, rules, agents, hooks) by running real `claude -p`
sessions through promptfoo. Microsoft Vally is an evaluation tool for the same kind of assets.

#312 set three conditions for adopting it: the same verdicts, no lost guarantee, and clearly less
code. A spike with Vally 0.23.0 ported four of our 32 cases and ran them in both harnesses on
Sonnet 5.6, three runs each.

| Case | Ours, runs passed | Vally, runs passed | Our rule (2 of 3) | Vally's rule (3 of 3) |
|---|---|---|---|---|
| `arch-routing-layer-placement` | 0/3 | 3/3 | **differs**: fail / pass | **differs**: fail / pass |
| `rule-routing-domain-layer` | 3/3 | 2/3 | same: pass / pass | **differs**: pass / fail |
| `tax-knowledge-deadline-chain`, with the skill | 3/3 | 3/3 | same | same |
| `tax-knowledge-deadline-chain`, without the skill | 3/3 | 3/3 | same | same |
| `tax-code-refactor-calculation` | 3/3 | 3/3 | same | same |

- With one pass rule for both harnesses, one case differs under our rule and two under Vally's.
- **The cause of the differences is undetermined.** Grading single runs is not the cause where we
  checked it. Chance and an effect of the harness both remain possible, and three runs cannot
  separate them.
- **Isolation was weak in both harnesses.** At the tested commit, both left `evals/` in the fixture
  and left the source repository's git history reachable in the code-change case. No session read
  hidden material, but nothing prevented it. #353 has since closed both gaps in our harness; the
  archived Vally specs still have them.

Constraints:

- The evals run on a Claude subscription, not an API key.
- Vally has no Claude Code executor that we can install, so we would maintain one.

## Decision

**We will keep the promptfoo harness in `evals/`.** None of the three conditions was met:

- **Same verdicts:** not shown. At least one case differs under either pass rule.
- **No lost guarantee:** not met. Vally's built-in `run-command` grader passes when a test filter
  matches no tests; ours fails.
- **Clearly less code:** not met. Vally could replace about 500 lines, but we would add an executor
  and keep about 400 lines that run Claude and read its output, plus the stamps, the commit gate and
  the lift rule.

## Options considered

| # | Option | Effect on the evals | Effort (rough) |
|---|---|---|---|
| Baseline | Keep our harness | None | None |
| A | Replace the runner and graders with Vally | New executor, different pass rule, new reports | Port the remaining 28 cases, maintain an executor |
| B | Use only Vally's comparison statistics | Adds confidence intervals and a McNemar test | Convert our results, add a separate judge model |
| C | Use only `vally lint` | Adds a static check of the skills | Small |

### Baseline: keep our harness

- ➕ No migration. It keeps the 2-of-3 rule, frozen inputs, stamps and the commit gate.
- ➖ We maintain all of it ourselves, and it has no statistics beyond pass counts.

### A: Replace the runner and graders

- ➕ Hidden tests, worktrees and with/without experiments are built in.
- ➕ Reports include tokens, turns and tool calls for each case.
- ➕ It rejects a spec whose hidden tests are inside the fixture repository.
- ➖ We maintain a Claude Code executor.
- ➖ It is not stable yet: 18 of the 21 releases from 0.3 to 0.23 list breaking changes, and 0.22
  replaced the pass rule.
- ➖ An empty test filter passes unless we add our own check.

### B: Use only the comparison statistics

- ➕ The McNemar test needs only paired pass/fail grades, so the method suits our results.
- ➖ This is a limit of the CLI, not of the test: `vally compare` always runs an LLM judge first, and
  leaves out pairs the judge could not score. The judge cannot use our Claude subscription.
- ➖ With three pairs, an exact McNemar test cannot go below p = 0.25. If we want this test, we can
  compute it from our own results.

### C: Use only `vally lint`

- ➕ Quick, and needs no model calls.
- ➖ Its only finding was one skill over 500 lines, which is not worth a dependency.

## Consequences

**Easier**

- No migration, and no new dependency that often breaks.

**Harder / accepted risks**

- We keep maintaining `evals/provider.js`, `evals/lib/` and `evals/scripts/`.
- We accept that the verdict differences are unexplained.
- This is not a one-way decision: the cases are small YAML files that can be ported later.

**Follow-ups / revisit triggers**

- Microsoft publishes its `claude-cli` executor, Vally reaches 1.0, or we need LLM-judged answers.
- A new comparison must use one pass rule for both harnesses and more than three runs per case. Its
  fixtures must leave out `evals/` and hide the source history, as our harness now does.
- It must also cover what the spike did not: Windows, agent routing, frozen inputs and the other
  cases (28 at the time, more since #353).

## Verification

| Claim | Status |
|---|---|
| Runs passed per case | ✅ Verified: `runs.csv` in the evidence folder, 2026-12-31 |
| Single-run grading agrees | ✅ Verified for three cases: our rules gave the same result on all 16 Vally transcripts, checked 2027-01-01. ⚠️ Not checked for `tax-code-refactor-calculation` |
| No session read hidden material | ✅ Verified: tool calls and results of all 35 sessions searched for `evals/`, the hidden test names and git history, 2027-01-02. Two of our code-change sessions listed the last five commit titles |
| Cause of the verdict differences | ⚠️ Not verified |
| An empty test filter passes in Vally | ✅ Verified: run with a filter that matches nothing, exit code 0, 2026-12-31 |
| About 500 lines replaced, about 400 kept | ✅ Counted at `fec32bb` (518 and 413). ⚠️ What a production version would add is a rough estimate |
| `vally compare` needs an LLM judge | ✅ Verified in the 0.23.0 package code and the [compare docs](https://microsoft.github.io/vally/reference/cli/compare/), 2027-01-01. ⚠️ The command was not run |
| 18 of 21 releases list breaking changes | ✅ Verified: [release notes](https://microsoft.github.io/vally/release-notes/0.23.0/) 0.3 to 0.23, 2026-12-31 |
| A `claude-cli` executor exists but is not on npm | ✅ Verified: [0.10 release notes](https://microsoft.github.io/vally/release-notes/0.10.0/), and npm returns 404 for the package, 2026-12-31 |
