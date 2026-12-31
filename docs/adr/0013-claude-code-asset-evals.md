# 0013. Claude Code asset evals: keep our harness, not Microsoft Vally

- Status: Accepted
- Date: 2026-12-31

## Context

`evals/` tests the Claude Code assets (skills, rules, agents, hooks) by running real `claude -p`
sessions through promptfoo. Microsoft Vally is an evaluation tool for the same kind of assets, so
#312 asked whether it should replace all, part or none of `evals/`. Adopting it required the same
verdicts, no lost guarantee, and clearly less code.

A spike with Vally 0.23.0 ported four cases and ran them in both harnesses on Sonnet 5.6, three
runs each. None of the three conditions was met:

- **Verdicts:** two of four differed. Regrading the Vally transcripts with our rules gave the
  same verdicts, so grading was not the cause. The model behaved differently between runs, and
  three runs cannot separate chance from a real difference.
- **Guarantees:** Vally's `run-command` grader passes when a test filter matches no tests; ours
  fails. Vally also passes a case only when every run passes, where ours needs 2 of 3.
- **Code:** Vally could replace about 500 lines, but we would maintain a Claude Code executor and
  keep the code that runs Claude, the stamps, the commit gate and the lift rule. Vally's release
  notes mention a `claude-cli` executor (0.9 to 0.12), but it is not on public npm.

Vally is also still changing quickly: 18 of the 21 releases from 0.3 to 0.23 list breaking changes,
and 0.22 replaced the pass rule.

## Decision

- **Keep the promptfoo-based harness in `evals/`** and do not adopt Vally, in whole or in part.
- **Do not add Vally for its statistics.** Its confidence intervals and McNemar test need an LLM
  judge, which cannot use the Claude subscription the evals run on.
- **Do not add `vally lint` alone.** Its only finding was one skill over 500 lines, which is not
  worth a dependency.
- **Look again** if the `claude-cli` executor is published, Vally reaches 1.0, or we need
  LLM-judged answers.

## Consequences

- We keep maintaining `evals/provider.js`, `evals/lib/` and `evals/scripts/` ourselves. How the
  evals work is documented in `docs/TESTING.md`.
- A later comparison needs more than three runs per case before a different verdict counts as
  evidence.
- The spike did not cover Windows, agent routing, frozen inputs or the other eval cases, so a new
  evaluation must check them.
