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
- **Missing `Date` header.** MimeKit returns `DateTimeOffset.MinValue`; the sync uses the
  Unix epoch as a stable sentinel so the report name is deterministic across replays.
- **UI dates follow the Region format setting** (#262, #269), never the OS calendar.
  `DateDisplay` formats with the chosen culture's short-date pattern and falls back to ISO
  8601 when that calendar is not Gregorian; `DateInput` parses what the user typed with the
  same culture; `RegionFormatService` applies the setting. A date field the user edits is
  shown with a four-digit year so it reads back as the same date.
- **Stored text and exports stay ISO and invariant.** Filters, stored text and exported files
  use `yyyy-MM-dd` and invariant numbers (`PpOpoXmlSerializer` writes with
  `CultureInfo.InvariantCulture`; #255), and error text quotes ISO dates, so a Thai or Hijri
  calendar cannot shift the year (#225).

## Consequences

Tests that pin time use `FixedTimeProvider` with an explicit local zone; boundary cases
(23:30 UTC on New Year's Eve, DST) are covered in `TimeProviderExtensionsTests` and the
dashboard and import handler tests.
