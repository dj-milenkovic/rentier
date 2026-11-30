# 0004. Error handling at boundaries

- Status: Accepted
- Date: 2026-11-30

## Context

Infrastructure returns `Result<T, Error>`; exceptions are not control flow (CLAUDE.md rule
6). Third-party libraries (MailKit, CsvHelper, AngleSharp, D-Bus, Velopack) throw from
unrelated hierarchies, and cancellation must stay distinguishable from failure.

## Decision

- **Boundary translation.** Where Rentier calls code that can fail in ways that cannot be
  enumerated, the adapter catches broadly and returns a `Result` failure; only the
  caller's cancellation propagates:
  - `IbkrCsvParser`: any read or CSV failure on a user-supplied file is an expected parse
    failure; a malformed statement surfaces as a `Result` the processing handler records.
  - `NbsWebScraper`, `TimeAndDateHolidayScraper`: third-party HTML → `NBS_SCRAPE_ERROR` /
    `HOLIDAY_PARSE_ERROR`.
  - `ImapMailboxSyncService`: MailKit surfaces connection, protocol, authentication and
    socket failures through unrelated hierarchies; everything except caller cancellation
    (an internal timeout is not one) becomes an infrastructure failure.
  - `VelopackUpdateService`: network, disk, checksum and lock failures become a `Result`
    the UI can show. A failed update *check* is silent for the user but logged, since the
    result type has no failure channel and "no update information" is the right outcome.
    Download cancellation, including while waiting on the semaphore, is a `Result` too:
    those methods never throw. A cancelled semaphore wait must not release the semaphore.
  - `InstalledAppsEntrySync`: a locked or unreadable registry key never stops startup.
- **Application boundary.** `HandlerHelper.ExecuteAsync` turns an unexpected
  infrastructure exception into an `Error` value the ViewModel can show, instead of
  faulting a `ReactiveCommand`; cancellation is rethrown.
- **Timeouts vs cancellation.** An `HttpClient` `TaskCanceledException` is a timeout unless
  the caller's token is cancelled. `DatabaseInitializer` translates only its own timeout.
- **"Deliberately broad" catches** are allowed only where the failure must never stop the
  app and there is no caller to report to: `ThemeService` (missing or malformed settings
  file falls back to the default theme; failing to persist a preference must not break
  switching), `CredentialStoreFactory` (every D-Bus failure means "no Secret Service";
  fall back to `NullCredentialStore`), `GlobalExceptionLogging` (a read-only `Data`
  dictionary: logging twice beats not logging), `LoggingSession` (a read-only profile must
  not stop the app), `FolderLauncher` (shell launch failures vary by platform; the caller
  shows the path).
- **What an `Error` may contain.** Error messages shown to users and written to logs carry
  codes, never raw exception or parser messages: those can include platform and account
  details (credential stores), environment details, internal URLs and paths (updater),
  or statement content (parser). The exception is attached to the log call; its message
  is never put in the template.
- **Idempotent deletes.** Deleting a credential that does not exist succeeds
  (`CREDENTIAL_NOT_FOUND` on delete is not an error). In `DeleteMailboxCommandHandler`
  any other credential failure is logged as a warning and must not block the DB delete.

## Consequences

New adapters follow the same shape: catch at the boundary, return `Result`, rethrow
caller cancellation, put codes (not messages) into `Error`.
