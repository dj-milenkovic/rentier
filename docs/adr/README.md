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
| [0013](0013-claude-code-asset-evals.md) | Claude Code asset evals: why we keep our own harness instead of Microsoft Vally |

## Writing a new ADR

Copy the shape below to `NNNN-short-title.md` (next free number) and add it to the table.
Add a decision to an existing ADR when it belongs to that area; start a new one when it
does not. Name the code it governs by type or member (`ProcessReportsCommandHandler.RecordOutcomeAsync`),
never by line number.

```markdown
# NNNN. Title

- Status: Accepted
- Date: YYYY-MM-DD

## Context
What forces the decision: the problem, constraints, what goes wrong otherwise.

## Decision
The decisions, one bullet each, each naming the code it governs.

## Consequences
What becomes easier or harder; what a change to this area must keep true.
```
