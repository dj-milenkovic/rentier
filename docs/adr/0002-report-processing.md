# 0002. Report processing

- Status: Accepted
- Date: 2026-12-17

## Context

`ProcessReportsCommandHandler` turns imported broker statements into PP-OPO filings. A
lost or duplicated income event is a wrong tax filing, so the handler must be
all-or-nothing per report, keep going when one report fails, and never mark a report
`Processed` while income is missing.

## Decision

**Atomicity and isolation**
- Each report is processed in its own unit of work; its filings and its new status commit
  together with one `SaveChangesAsync`. A storage failure surfaces at that single commit,
  so a report ends as pending retry with no filings, never `PartialError` with some
  filings persisted.
- Only processing and the commit sit inside the per-report `try`. Once committed, the
  outcome is final; nothing after that point may route the report to the failed-attempt
  path, which would count it twice.
- The per-report `catch` is the isolation boundary: one report failing unexpectedly (DB
  error, failed commit, a bug) must not abort the rest. The catch only classifies; all
  I/O for the outcome happens in `RecordOutcomeAsync`, which never throws.
- Only the caller's cancellation stops the run. An `OperationCanceledException` the caller
  did not request (an internal timeout) is an unexpected failure of that report.
- Reports are loaded one at a time (#191): the run lists the pending ids up front
  (`GetPendingIdsAsync`) and loads each report (`GetPendingAsync`) just before processing
  it, so only one statement is in memory. The load sits outside the per-report `try`: a
  storage failure while loading fails the run, as a failure to list the ids does. A report
  deleted or processed elsewhere since the ids were listed is skipped. The loop is not an
  `IAsyncEnumerable`: an open reader would hold a read lock across the per-report commits.

**Failed attempts**
- When nothing was persisted, the attempt is recorded so the failure is visible and
  bounded: the report stays `Init` and is retried by the next run until
  `MAX_PROCESSING_ATTEMPTS` failures move it to `Error` for manual attention.
- `RecordFailedAttemptAsync` re-reads the report in a fresh unit of work instead of
  reusing the in-memory instance: a failed commit may already have applied a status to it
  that never reached the database. A report deleted (or processed elsewhere) meanwhile is
  reported as such.
- Recording the attempt is deliberately broad: it runs on the failure path, so its own
  failure must not replace the original reason or stop the run.
- Repositories do not return `Result`, so a failure to save a *rejection* is translated
  in the handler: the rejection, not the storage error, stays the recorded reason.
- `SyncAllCommandHandler` processes pending reports even when the mailbox sync failed: a mailbox
  outage must not hold back reports imported manually or by an earlier sync.
- Failed attempts persisted nothing, so `SyncAllCommandHandler` puts them in its result,
  not only in the live log; they stay visible after the sync screen is closed.

**Events inside a report** (what counts as income and how duplicates are decided:
[Income scope](../../.claude/skills/rentier-tax-rules/SKILL.md#income-scope))
- Dividends first, then credit-side interest, preserving error-list ordering. Debit
  interest is a cost and is never filed.
- A row the parser could not use (bad amount or date, unpaired withholding) is income that
  never became an event: it counts as a failed event, so the report cannot end as
  `Processed` with tax silently under- or over-stated.
- The unit of work's filing repository includes filings staged earlier in the same
  report, so a repeated or corrected event inside one statement is detected before commit.
- The same income event already filed with the same gross and withholding is an idempotent
  skip. With a different gross or withholding (a broker correction) a second filing is never
  created silently. Withholding is compared because the credit is a filed field
  (`PorezPlacenDrugojDrzavi`): a filing with stale withholding is wrong even when tax payable
  is unchanged. The quoted filing is the same-gross one when there is one, else the first.
- Storage failures while filing an event are not caught as a failed event (that would
  commit the rest as `PartialError` and lose the event for good); they fail the whole
  report, which is retried.
- `RATE_SOURCE_UNAVAILABLE` defers the whole report: the rate may exist, and committing
  now would turn a temporary outage into a permanent event failure. The deferral is a
  failed attempt that counts towards `MAX_PROCESSING_ATTEMPTS`.
- A missing holiday year (`HOLIDAYS_UNAVAILABLE` from `IHolidayCalendarProvider`) defers
  the whole report too, but as a **postponement** (`Report.RecordPostponement`,
  `FailedAttemptKind.Postponed`) that does not use up an attempt: three offline syncs must
  not move a report to `Error`, where it would never be retried. See the
  [filing deadline rules](../../.claude/skills/rentier-tax-rules/SKILL.md#filing-deadline).
- A business-rule violation (`DomainException`) fails one event; anything else propagates
  so the caller can retry (`IncomeEventFiler`).

**Manual import**
- `ImportReportCommandHandler` validates the CSV before anything is persisted, then checks
  for duplicates, persists, and runs the pipeline. If the report's own processing failed
  without persisting anything, the user is told; it is not a successful import.
- A downloaded statement's suggested name ends with part of the report id, so that two reports
  never share a name and delete and re-import is not refused as a duplicate. Manual import accepts
  identical content under another name, because that is a way to retry a failed report.
- Deleting a report deletes its filings first, in the same unit of work (application-level
  cascade, not a DB FK cascade), so a failure never leaves orphans.

**Privacy**
- Log entries carry error codes (and an attached exception object), never parser or exception
  messages: those embed raw cell values (amounts, rates, tickers). `Error.Message` values can
  quote that content; they are shown to the user and recorded on the report, never put in a
  log template. See [0010](0010-logging-and-privacy.md).

## Consequences

Any change to `ProcessReportsCommandHandler`, `IncomeEventFiler` or `SyncAllCommandHandler`
must keep the per-report commit boundary and the failed-attempt bookkeeping;
`ProcessReportsUnitOfWorkTests` and `ProcessReportsCommandHandlerOutcomeTests` pin them.
