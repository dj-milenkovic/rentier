# 0010. Diagnostic logging and privacy

- Status: Accepted
- Date: 2026-12-17

## Context

Users send log files for support. Statements, account ids, IBANs and paths contain
personal and financial data that must never reach a log.

## Decision

- Log statement facts as ids, counts and error codes only; never amounts, tickers, account ids
  or raw parser/exception messages (`IbkrCsvParser`, `ProcessReportsCommandHandler`). EF
  Core's `EnableSensitiveDataLogging` is never enabled (`SensitiveLoggingTests`).
- A failed taxpayer profile load in `ManualFilingViewModel` logs only the exception type: the
  message could carry a name or street address, which `PiiRedactor` cannot recognise.
- `PiiRedactor` scrubs the user profile path (both slash forms), email addresses, IBKR account
  ids (`U…`, `F…`, `DU…`, `DF…`, and the form with hidden digits, `U***0001`, matched with lookarounds so ids inside file names match),
  IBANs (minimum length excludes ISINs), dashed Serbian account numbers and other long digit
  runs (JMBG-length); ISO dates and file-name stamps are left alone. It is the last line of
  defence: it cannot recognise amounts or tickers, so those must never reach a log call. It fails closed: writing nothing is safer than writing
  unscrubbed text.
- `SafeExceptionRenderer` matches CsvHelper exceptions by type name (Desktop has no
  CsvHelper reference) and walks the hierarchy.
- Serilog's level switch is the single gate; the Microsoft minimum is not left at
  Information, which would silently drop Debug events. Chatty namespaces (SQL text, URLs,
  connection details) have overrides the Debug toggle never loosens.
- One file per day, kept for `RETENTION_DAYS` (age is the real limit, count a backstop);
  never roll on size, and share the file, so a second instance (or one still exiting)
  appends to the same day file instead of creating `_001` files.
- On Linux and macOS the data root (database and logs) is owner-only (0700): `Program`
  creates it before logging starts, because creating the log folder inside it first would
  leave the root at the umask default (world-readable). `AppPaths.EnsurePrivateDirectory`
  creates it owner-only, so a new install has no world-readable window, and tightens a folder
  that already exists (installs that predate this); a failure to tighten is logged and never
  blocks startup. On Windows the per-user LocalAppData ACLs already restrict access.
- `GetFolderPath` without an option returns `""` on Linux when `~/.local/share` is missing, which
  made every path relative to the working directory. The root is therefore resolved with
  `SpecialFolderOption.Create`, and an empty, relative or failed result makes it unavailable,
  never a relative fallback. Parents that the framework creates get the umask default, not
  0700: they are shared XDG folders, not Rentier's to chmod. `ThemeService` derives `ui.json`
  from `AppPaths`. Known limit: with a relative HOME the framework's `Create` may leave empty
  folders under the working directory before the path is rejected; no data is written there.
- The startup banner (`Program.LogStartupBanner`) logs environment facts but deliberately no
  machine or user name.

## Consequences

`PiiRedactorTests`, `SensitiveLoggingTests` and the `*LoggingTests` classes pin
these rules.
