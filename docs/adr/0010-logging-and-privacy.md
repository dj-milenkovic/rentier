# 0010. Diagnostic logging and privacy

- Status: Accepted
- Date: 2026-11-30

## Context

Users send log files for support. Statements, account ids, IBANs and paths contain
personal and financial data that must never reach a log.

## Decision

- Log statement facts as counts and error codes only; never amounts, tickers, account ids
  or raw parser/exception messages (`IbkrCsvParser`, `ProcessReportsCommandHandler`). EF
  Core's `EnableSensitiveDataLogging` is never enabled (`SensitiveLoggingTests`).
- `PiiRedactor` scrubs the user profile path (both slash forms), IBKR account ids
  (`U…`, `F…`, `DU…`, `DF…`, matched with lookarounds so ids inside file names match), IBANs
  (minimum length excludes ISINs) and dashed Serbian account numbers; ISO dates and
  file-name stamps are left alone. It fails closed: writing nothing is safer than writing
  unscrubbed text.
- `SafeExceptionRenderer` matches CsvHelper exceptions by type name (Desktop has no
  CsvHelper reference) and walks the hierarchy.
- Serilog's level switch is the single gate; the Microsoft minimum is not left at
  Information, which would silently drop Debug events. Chatty namespaces (SQL text, URLs,
  connection details) have overrides the Debug toggle never loosens.
- One file per day, kept for `RETENTION_DAYS` (age is the real limit, count a backstop);
  never roll on size, and share the file, so a second instance (or one still exiting)
  appends to the same day file instead of creating `_001` files.
- Support info includes environment facts but deliberately no machine or user name.

## Consequences

`PiiRedactorTests`, `SensitiveLoggingTests` and the `*LoggingTests` in Infrastructure pin
these rules.
