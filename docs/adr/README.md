# Architecture Decision Records

Each file records a decision that is important and not obvious from the code: what was
decided, why, and where it applies. Code comments are banned inside member bodies
(see [ADR 0001](0001-code-comments.md)), so the "why" behind code lives here.

| ADR | Decision area |
|---|---|
| [0001](0001-code-comments.md) | Code comments: where they are allowed, and the ratchet that enforces it |
| [0002](0002-report-processing.md) | Report processing: atomicity, isolation, retries, duplicates |
| [0003](0003-exchange-rates.md) | Exchange-rate resolution: NBS authority, walk-back, broker cross-rates |
| [0004](0004-error-handling-boundaries.md) | Error handling at layer boundaries, cancellation, what errors may contain |
| [0005](0005-persistence.md) | Persistence: DbContext lifetime, units of work, SQLite specifics |
| [0006](0006-dates-and-time.md) | Dates and time: local vs UTC calendars, deadlines and imported holidays, region formats, the single clock |
| [0007](0007-statement-parsing-and-tax.md) | Statement parsing and tax computation |
| [0008](0008-mailbox-sync-and-credentials.md) | Mailbox sync and OS credential stores |
| [0009](0009-desktop-startup-and-ui.md) | Desktop startup, composition root, ViewModel and view patterns |
| [0010](0010-logging-and-privacy.md) | Diagnostic logging and privacy |
| [0011](0011-release-and-updates.md) | Release pipeline, installers and self-updates |
| [0012](0012-ci-and-tooling.md) | CI, dependency updates, mutation testing and Claude Code hooks |
| [0013](0013-claude-code-asset-evals.md) | Keep the promptfoo eval harness instead of Microsoft Vally |

## Writing a new ADR

Copy the template below to `NNNN-short-title.md` (next free number, never reused) and add it to the
table.

**These rules replace the older practice** of adding decisions to the ADR for their area. They apply
from ADR 0013 on. ADRs 0001 to 0012 still use the older format; add no new decisions to them. They
will be split into one ADR per decision once #355 and #356 merge. Those two were already open when
the rules changed, so they may still add to the area ADRs, and their decisions are split too.

- **One decision per ADR.** If you are writing "and also", split it.
- **An Accepted ADR is not rewritten.** Only its status may change, or a note, link or new fact may
  be added. A changed decision gets a new ADR that supersedes the old one, linked both ways.
- **List the alternatives**, including "keep the baseline", with honest pros and cons.
- **Record the accepted risks**, and what would make us revisit the decision.
- **Facts carry evidence.** Mark each claim as verified (source and date) or not verified. Mark
  estimates as rough.
- **Keep the Context neutral**, and write the Decision as "We will ...".
- Name the code it governs by type or member (`ProcessReportsCommandHandler.RecordOutcomeAsync`),
  never by line number.

Status goes from Proposed to Accepted, and later possibly to Superseded by NNNN. A proposal can also
end as Rejected or Withdrawn; keep it, so the reasons are not lost.

Put evidence files in `docs/adr/evidence/NNNN/`. Evidence that contains eval answers goes in
`evals/results/adr-NNNN-.../` instead, because eval fixtures include `docs/` but not `evals/`.

```markdown
# NNNN. Short title that states the decision

| | |
|---|---|
| Status | Proposed / Accepted / Rejected / Withdrawn / Superseded by NNNN |
| Decision | One-sentence summary. |
| Proposed date | YYYY-MM-DD |
| Decision date | YYYY-MM-DD |
| Deciders | Who approved it |
| Proposed by | Name |
| Source | Issue, PR or discussion |
| Evidence | Link to the evidence files |
| Supersedes / Superseded by | Link, both ways (omit if none) |

## Context
Neutral facts and constraints. What is the problem, and what limits us?

## Decision
"We will ...". The decision, why, and any conditions.

## Options considered

| # | Option | Affected behaviour | Effort (rough) |
|---|---|---|---|
| Baseline | ... | ... | ... |
| A | ... | ... | ... |

### Baseline: name
- ➕ Pro
- ➖ Con

### A: name
- ➕ Pro
- ➖ Con

## Consequences

**Easier**
- ...

**Harder / accepted risks**
- Include one-way paths.

**Follow-ups / revisit triggers**
- What would make us revisit this decision?

## Verification

| Claim | Status |
|---|---|
| ... | ✅ Verified (source, date) / ⚠️ Not verified |

## Governance
Optional: only when the decision needs active enforcement (a test, a CI check, a review rule).
```
