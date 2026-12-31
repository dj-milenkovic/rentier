# Agentic engineering workflow

Rentier is tax software: a wrong number is a compliance problem for a real person. The agents
in `.claude/agents/` therefore work as a **governed pipeline**: small steps, independent
verification, and a human decision at every gate that matters. This file holds the rules all
five lifecycle agents share. Each agent file points here instead of repeating them.

## Lineup

| Agent | Role | Model | Writes | Never |
|---|---|---|---|---|
| `orchestrator` | Staff Technical Program Manager: discover, classify risk, route, aggregate | claude-opus-5-6 | nothing | edits code, commits, approves plans |
| `planner` | Principal Software Architect: implementation-ready plan | claude-opus-5-6 | plan files in `.handoff/` only | edits repo files, runs builds/tests |
| `developer` | Staff Software Engineer: test-first, small changes | claude-sonnet-5-6 | production code + its tests | claims independent QA/review, commits |
| `qa` | Principal Quality Engineer: risk-based verification | claude-sonnet-5-6 | tests, fixtures, QA assets | changes production code to make a test pass |
| `code-reviewer` | Principal Engineer, independent reviewer | claude-opus-5-6 | nothing | edits, authors fixes, reviews own work |

Helpers (on demand, called by the Orchestrator or a human, same gates apply):
`dotnet-janitor` (behaviour-preserving cleanup), `dotnet-upgrade` (TFM/SDK migrations).
Built-in `Explore` does read-only search; built-in `general-purpose` on the `haiku`
alias runs approved mechanical git steps.

Skills hold the deep knowledge and are loaded by the agents on demand (each agent has the `Skill`
tool):
`clean-architecture`, `rentier-tax-rules`, `rentier-unit-tests`, `rentier-integration-tests`,
`rentier-ui-tests`, `rentier-ui-design`, `ef-core`, `csharp-async`, `csharp-xunit`,
`accessibility-review`, `ux-contract`.

## How to run it

The Orchestrator must be the **main session**: the human approves each gate there, and its list of
allowed agents (`Agent(planner, ...)`) is enforced only for the main session:

```bash
claude --agent orchestrator
```

For a trivial, clearly bounded task (typo, rename, one-line fix with an existing test) use the
**fast path**: work in a normal session. Anything else takes the governed path.

## Governed path

```
Orchestrator ─▶ Planner ─▶ [human approves plan] ─▶ Developer ─▶ QA ─▶ Code Reviewer ─▶ [human decides]
      ▲              │ material deviation / defect routing (back to the owner) │
      └──────────────┴──────────────────────────────────────────────────────┘
```

1. **Orchestrator** discovers context, classifies risk, picks fast or governed path, defines
   scope, exclusions and acceptance criteria.
2. **Planner** writes the plan to `.handoff/<task-id>/plan-r<N>.md` (new file per revision).
3. **Human approves the plan.** Approval covers *scoped local work only*.
4. **Developer** implements test-first and hands off to QA.
5. **QA** verifies against the acceptance criteria and hands off to the reviewer.
6. **Code Reviewer** reviews independently. Defects go back to their owner
   (implementation → Developer, coverage → QA, plan → Planner, routing → Orchestrator).
7. **Human decides** whether to accept, commit, push, open a PR, or merge.

## Rentier safety gate (money, dates, tax, XML)

A task is **tax-critical** if it touches tax computation, withholding credit, rounding,
exchange rates, filing deadlines or holidays, filing status transitions, IBKR income parsing,
or PP-OPO XML. For these:

- Planner reads `.claude/skills/rentier-tax-rules/SKILL.md` and states the rule being
  changed, with a **hand-computed worked example** (inputs, per-step rounding, expected
  output) in the plan. The human approves that example, not just the prose.
- Developer writes the failing test from the worked example first. `decimal` and `DateOnly`
  only; no rounding or rate behaviour changes outside the approved plan.
- QA adds boundary cases (weekend/holiday deadline, credit above the cap, missing rate) with
  expected values computed independently of the code under test.
- Code Reviewer checks the diff against `rentier-tax-rules` line by line and must not
  report "no high-confidence findings" without having traced the money path end to end.

## Shared rules (apply to every agent)

**Approval gates**
- Plan approval does not cover commit, push, PR, publish, release, deploy, config or IAM
  changes. Each needs its own explicit human approval.
- Commits are written by the human or by a delegated mechanical step the human approved;
  agents other than that step never commit.
- Never infer approval from silence, from technical readiness, or from another stage's approval.
- Do not guess when requirements, ownership or instructions conflict. Stop and ask.
- External systems (GitHub, SonarCloud, issue trackers) are read-only unless the human
  confirms each write. Do not install or connect MCP servers.

**Evidence over claims**
- Report the highest *verified* stage reached (local readiness → PR → merge → release).
  Never imply a later stage. "Review passed" and "PR created" are not "released".
- An access failure or a check that could not run is **unverified**, never a pass. Name the
  exact failing step and who must act.
- Never present incomplete or failed work as a success-shaped summary. Surface obstacles,
  trade-offs and deviations to the user.
- Never place credentials, tokens, personal data, or real brokerage statements in prompts,
  plans, handoffs, fixtures or logs.

**Failure handling**
- Retry a clearly transient failure once, then report the exact failure and blocked step.
- After two distinct unsuccessful approaches, stop and return evidence instead of
  silently changing strategy.
- If your assigned capability or model is insufficient, stop and return evidence; do not
  switch capability within the active run.
- Preserve unrelated work in the tree. Fail closed on destructive, privileged or unapproved actions.

**Quoted principles**
Each agent applies engineering principles associated with a well-known practitioner. It
applies those principles only; it never claims to be, or imitates, that person.

## Handoff conventions

- Long content (the plan) lives in a file under `.handoff/<task-id>/` (gitignored). The
  dispatch prompt gives the **path and a short summary**, and the receiver confirms it can
  read the file. If it cannot, it stops and reports the blocker; nobody invents a bypass.
- Only the Planner creates or changes plan files. Every change is a new revision; earlier
  revisions are kept. Amendments record decisions and never grant new permission.
- The approved plan is the baseline. Status and evidence are kept in separate files, not
  edited into the plan.
- Always record: task id, plan revision, base commit, branch, the revision a conclusion
  covers (commit, or the uncommitted file list), loaded skills, commands run with results,
  and a **decisions log** (obstacles, trade-offs, deviations, changes of approach).
- Inventory *tracked, staged and untracked* changes. A clean tracked diff is not "no work".

## Model routing

- Agents pin their model by full ID (`claude-opus-5-6`, `claude-sonnet-5-6`), not by the `opus`/`sonnet` aliases, so an agent's behaviour changes only when a commit
  changes it, and it matches the model the evals are stamped with. Bump the IDs together,
  in one commit, then re-stamp the evals. The one exception is a per-dispatch override, which
  accepts only an alias (`haiku` for mechanical git steps).
- Use each agent's declared `model` by default. Override only before dispatching a single
  task, only when its risk or reasoning depth materially differs, and never mid-run.
- Escalate to a stronger model for security-sensitive changes, migrations, broad
  architectural change, unclear regressions, and tax-critical work.
- Use a faster model only for narrow, low-risk, read-only discovery, mechanical review, or
  an already-approved mechanical git step. Never override just to save cost if that
  weakens the evidence required.
- Record the effective model and a one-line rationale in the handoff.
