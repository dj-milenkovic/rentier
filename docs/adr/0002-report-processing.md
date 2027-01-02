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
- Rejections are in that result too, so a sync whose only problem is a rejected statement does not
  end with "0 errors".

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

**Redundant mail copies (#336)**
- A mail report is removed instead of committed when every event was `AlreadyFiled` (at least
  one event), the parser reported no row diagnostics, and the same importer has a `Processed`
  report with identical bytes (`ReportRepository.HasProcessedCopyAsync`). The removal commits
  in the same unit of work that evaluated the events.
- The rule reads the outcomes of `IncomeEventFiler`, so it cannot drift from the duplicate
  rule. Any new filing, correction, diagnostic, rejection or deferral keeps the report.
- The identical copy is required so that a statement that merely overlaps others, such as a
  yearly one, stays listed.
- Manual imports are never removed: the user asked for them, and importing again is a way to
  retry.
- Limits: only byte-identical files match, and a removed copy leaves no name behind, so a replay
  downloads and removes it again. So does every incremental sync while a failed message holds the
  cursor below it. If one of its filings was deleted meanwhile, that sync files the income again.
  There is no hash column, because the query runs only for a mail report with nothing to file.

**Expected accounts (#254)**
- An importer may name the IBKR accounts it expects (`Importer.ExpectedAccountIds`, at most
  `ExpectedAccounts.MAX_ACCOUNTS`). With none, nothing is checked; only blank text means none, because
  separators alone (`, ;`) saved by mistake would silently turn the check off. Otherwise the statement must name at
  least one account and only expected ones, or the whole report is rejected and creates no filings.
- The rule lives in Domain (`ExpectedAccounts.Check`), not in the parser: which accounts are
  acceptable is a business rule. The parser only reports the ids it could read and the rows it could not.
- IBKR statements hide the middle digits of the account (`U***4567`), so requiring a full id would
  reject every such statement. `BrokerAccountId` accepts both forms, on the statement and in the
  settings. Two full ids must be equal. When either is masked, `BrokerAccountId.Matches` compares the
  prefix and the visible last digits; a full id must end with all the visible digits. At least 4 must be visible, which is what IBKR shows, after at
  least two asterisks: `PiiRedactor` leaves a single one alone as ordinary text, and every id the Domain
  accepts must be redacted. More asterisks mean nothing, so one form is stored and duplicates collapse.
- **Accepted limit:** a masked id cannot tell apart two accounts with the same prefix and the same last
  4 digits, so a statement for such another account passes. The statement holds nothing better to
  compare, and entering the full id does not help while the statement is masked.
- An unreadable account beside a readable one is a mismatch, even if the readable one is expected:
  the statement may cover an account nobody approved. A blank or truncated account row counts as
  unreadable, because the list is incomplete. If no account is readable, it is missing.
- A statement that lists several accounts is accepted when every one is readable and expected, so
  consolidated statements can be used.
- The gate (`ProcessReportsCommandHandler.AccountRejection`) runs after the parse and before events,
  holidays and rates, so a foreign statement causes no lookup.
- It runs at processing, not at mailbox sync, so one check covers mail and manual imports.
- It is a rejection, not a failed attempt: the same statement and accounts always give the same
  answer, so a retry would only delay it.
- It fails closed: a pinned importer rejects a statement with no readable account, and corrupt stored
  accounts throw, which ends as a failed attempt and never as a filing.
- Changing the expected accounts keeps the UID cursor: it changes which statements are accepted, not
  which mail matches. To recover from a wrong pin, delete the rejected report, then import the file
  again or replay the sync from a date; a report in `Error` blocks another with the same name.
- Rejection messages and log entries carry no account id. The sync log and summary name the importer
  (`ReportRejection.ImporterName`), because several importers can receive a file with the same name; the
  name is never put in an `ILogger` template. A pin is never set automatically from the
  first import: that would trust whatever statement arrived first.

**Manual import**
- `ImportReportCommandHandler` validates the CSV before anything is persisted, then checks
  for duplicates, persists, and runs the pipeline. If the report's own processing failed
  without persisting anything, or the report was rejected (`ProcessReportsResult.Rejections`), the
  user is told; it is not a successful import.
- The same holds when every income row failed and the report was committed as `Error`
  (`ProcessReportsResult.FullyFailedReportIds`, matched by id because names repeat across importers). This
  includes a statement with only broker corrections, so the text sends the user to the existing filings
  too. `PartialError` and already-filed rows stay successes.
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
