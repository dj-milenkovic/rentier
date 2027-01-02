# 0004. Error handling at boundaries

- Status: Accepted
- Date: 2026-12-17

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
    Velopack's `UpdateManager.CheckForUpdatesAsync` takes no token, so
    `VelopackManagerAdapter` stops waiting on cancellation with `WaitAsync`, and runs the
    check under `Task.Run` so any synchronous work before its first await stays off the
    caller's (UI) thread.
  - `InstalledAppsEntrySync`: a locked or unreadable registry key never stops startup.
- **Application boundary.** `HandlerHelper.ExecuteAsync` turns an unexpected
  infrastructure exception into an `Error` value the ViewModel can show, instead of
  faulting a `ReactiveCommand`; cancellation is rethrown.
- **Timeouts vs cancellation.** An `HttpClient` `TaskCanceledException` is a timeout unless
  the caller's token is cancelled. `DatabaseInitializer` translates only its own timeout.
- **"Deliberately broad" catches** (`catch (Exception)`) are allowed only where the failure
  must never stop the app and there is no caller to report to: `ThemeService` (a missing or
  malformed settings file falls back to the default theme; failing to persist a preference
  must not break switching) and `CredentialStoreFactory` (every D-Bus failure means "no
  Secret Service"; fall back to `NullCredentialStore`). `ThemeService`'s two catches are empty blocks, so their
  explanation stays as the only content of the block (see [0001](0001-code-comments.md)).
  `App.ImportHolidaysAsync`, the startup holiday import, is not awaited and nothing observes
  its task, so it catches broadly and logs an unexpected failure (a storage error, say)
  instead of leaving an unobserved task exception.
  `AppearanceSettingsViewModel.TrySetCulture` catches broadly: `SetCulture` runs every
  `CultureChanged` and `PropertyChanged` subscriber synchronously, so the failure set is open,
  and it is called from a property pipeline that has no caller to report to (an escaped
  exception would end the language pipeline). The user is told through `LanguageError` and the
  previous language is restored.
- **No partial exports.** After a failed write, `FileSaveService` deletes the file and rethrows
  the write error. The stream is closed before the delete, because deleting a file that is
  still open fails on Windows and would mask the original error.
- **Narrow catches** by exception type where the failure set is known and must never stop the
  app: `GlobalExceptionLogging` (`NotSupportedException` or `ArgumentException` from a
  read-only `Data` dictionary: logging twice beats not logging), `LoggingSession` (`IOException`
  or `UnauthorizedAccessException`: a read-only profile must not stop the app) and
  `FolderLauncher` (shell launch failures vary by platform; the caller shows the path).
- **What reaches a log.** Log entries carry error codes, never raw exception or parser
  messages: those can include platform and account details (credential stores), environment
  details, internal URLs and paths (updater), or statement content (parser). The exception is
  attached to the log call; its message is never put in the template. Other
  `Error.Message` values can still quote statement content; the user sees them and the report
  records them, so they must never be copied into a log call. See [0010](0010-logging-and-privacy.md).
- **The parser never returns exception text (#289).** CsvHelper messages quote the raw record, so
  `PARSE_EXCEPTION` from `IbkrCsvParser` carries a fixed message, with the row number when known, and the
  exception object goes only to the log. Reasons stored before this rule may still hold exception
  text. They were left in place because `Report.LastProcessingError` is neither displayed nor logged;
  anything that starts displaying it must handle them first.
- **Idempotent deletes.** Deleting a credential that does not exist succeeds
  (`CREDENTIAL_NOT_FOUND` on delete is not an error). In `DeleteMailboxCommandHandler`
  any other credential failure is logged as a warning and must not block the DB delete.

## Consequences

New adapters follow the same shape: catch at the boundary, return `Result`, rethrow
caller cancellation, put codes (not messages) into `Error`.
