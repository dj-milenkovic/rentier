# 0006. Dates and time

- Status: Accepted
- Date: 2026-12-17

## Context

Deadlines are calendar dates the taxpayer must meet in Serbia (UTC+1/UTC+2), while email
timestamps and the mailbox cursor are machine bookkeeping. Mixing the two calendars
moves deadlines and loses or repeats emails around midnight.

## Decision

- **One clock.** The composition root registers a single `TimeProvider` (with `TryAdd`, so
  a host or test that registered its own keeps it). Application and Infrastructure take it
  by constructor injection and never read `DateTime.Now/UtcNow/Today`;
  `AmbientClockTests` enforce this by IL scan.
- **Local calendar** (`TimeProviderExtensions.GetLocalToday`) for what the taxpayer reasons
  about: "overdue" and "upcoming" on the dashboard (`GetDashboardQueryHandler`), the import
  date of a report, the manual-filing date checks, the rate walk-back's "today" in
  `ExchangeRateResolver`, the holiday years to import (current and next), and the sync
  "replay from" upper bound.
- **UTC calendar** (`GetUtcToday`) only for machine bookkeeping: the IMAP mailbox cursor
  (email dates are normalised to UTC), which `AddMailboxCommandHandler` and
  `ImapMailboxSyncService` use consistently.
- **Deadline shifting** (`FilingDeadlineCalculator`): the rules (payment date + 30 days, shift
  to a working day, the iteration guard) are in the
  [Filing deadline](../../.claude/skills/rentier-tax-rules/SKILL.md#filing-deadline) section of the
  `rentier-tax-rules` skill. The shift is re-checked each step because one shift can land on
  another holiday or weekend, and it is bounded by `MaxIterations`.
- **Holidays are imported, not seeded.** Serbian holidays come from the web
  (`IHolidayImporter`, `TimeAndDateHolidayScraper`), because variable-date holidays (Orthodox
  Easter, observed days) move every year. `HolidayCalendarProvider` imports the years a
  calculation needs (`HolidayCalendarCoverage.YearsFor`) and returns `HOLIDAYS_UNAVAILABLE`
  when one is missing, which blocks the calculation (see [0002](0002-report-processing.md)).
  Never compute a deadline on a calendar with a missing year: its holidays would count as
  working days. Rules and the `Web`/`Manual` source distinction:
  [Filing deadline](../../.claude/skills/rentier-tax-rules/SKILL.md#filing-deadline).
  With no saved range (the Holidays page was never saved), `GetHolidayConfQueryHandler`
  shows the current and next year, the years imported at startup.
  `HolidayRepository.SaveImportedYearAsync` commits a year's rows and its `HolidayImportedYear`
  marker in one transaction; should two imports of one year race past the "already imported"
  check, the year's primary key fails the second one, which rolls back without adding
  duplicate rows. `HolidayRepository.SaveHolidaysAsync` (the Holidays page save) compares the
  stored rows' `HolidayRevision` in the same transaction as its delete, so an import cannot
  commit in between.
- **Missing `Date` header.** MimeKit returns `DateTimeOffset.MinValue`; the sync uses the
  Unix epoch as a stable sentinel so the report name is deterministic across replays.
- **UI dates follow the Region format setting** (#262, #269), never the OS calendar.
  `DateDisplay` formats with the chosen culture's short-date pattern and falls back to ISO
  8601 when that calendar is not Gregorian; `DateInput` parses what the user typed with the
  same culture; `RegionFormatService` applies the setting. A date field the user edits is
  shown with a four-digit year so it reads back as the same date. Amounts follow the same
  setting (#268): `AmountInput` accepts grouped input only when it is grouped exactly as the
  culture prints it (any group sizes, e.g. hi-IN 3;2). The one ambiguity left is a lone
  separator followed by three digits: on a Serbian system `,` is the decimal separator, so
  "1,234" pasted from an English source is 1.234, not 1234, pinned on purpose by
  `AmountInputTests`. Manual filing never guesses an amount
  into a tax return (#262): Calculate stays disabled until gross reads as a positive amount
  and net is empty or an amount in the page's format, and `ManualFilingViewModel.ReadInput`
  refuses an unreadable one rather than send it. What the amounts feed:
  [The computation](../../.claude/skills/rentier-tax-rules/SKILL.md#the-computation-order-and-rounding-are-load-bearing).
- **Stored text and exports stay ISO and invariant.** Filters, stored text and exported files
  use `yyyy-MM-dd` and invariant numbers (`PpOpoXmlSerializer` writes with
  `CultureInfo.InvariantCulture`; #255), and error and exception message text formats any date
  or amount it quotes with the invariant culture (`string.Create(CultureInfo.InvariantCulture, ...)`,
  or the ISO helper in `ExchangeRateResolver`), so it quotes ISO dates and invariant amounts
  (`1234.56`): a Thai or Hijri calendar cannot shift the year (#225), and a Serbian Region
  format cannot turn the decimal point into a comma (#264). The suggested export file name's `yyyy-MM`
  (`ExportFilingCommandHandler.BuildFileName`) is formatted with the invariant culture too,
  so it matches the XML inside. A version before #225 may have saved a mailbox report's name
  under a non-Gregorian year (Thai 2569), so `ImapMailboxSyncService` also checks the legacy
  name (`BuildLegacyReportName`) before importing an attachment again.
  Text shown to the user passes an explicit culture (normally `CultureInfo.CurrentCulture`, which
  `RegionFormatService` sets). CA1305 is an error for `src/` (`.editorconfig`), so a call to an
  overload that takes a format provider must pass one; it does not check interpolated strings
  (#264), and the EF date filters are suppressed (ADR 0005) (#263).

## Consequences

Tests that pin time use `FixedTimeProvider` with an explicit local zone; boundary cases
(23:30 UTC on New Year's Eve, DST) are covered in `TimeProviderExtensionsTests` and the
dashboard and import handler tests.
