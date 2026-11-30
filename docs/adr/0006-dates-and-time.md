# 0006. Dates and time

- Status: Accepted
- Date: 2026-11-30

## Context

Deadlines are calendar dates the taxpayer must meet in Serbia (UTC+1/UTC+2), while email
timestamps and the mailbox cursor are machine bookkeeping. Mixing the two calendars
moves deadlines and loses or repeats emails around midnight.

## Decision

- **One clock.** The composition root registers a single `TimeProvider` (with `TryAdd`, so
  a host or test that registered its own keeps it). Application and Infrastructure take it
  by constructor injection and never read `DateTime.Now/UtcNow/Today`;
  `AmbientClockTests` enforce this by IL scan.
- **Local calendar** (`TimeProviderExtensions.LocalToday`) for what the taxpayer reasons
  about: "overdue" and "upcoming" on the dashboard, the year a manual import is filed under,
  the holiday-seeding year range, the sync "replay from" upper bound.
- **UTC calendar** (`UtcToday`) only for machine bookkeeping: the IMAP mailbox cursor
  (email dates are normalised to UTC), which `AddMailboxCommandHandler` and
  `ImapMailboxSyncService` use consistently.
- **Deadline shifting** (`FilingDeadlineCalculator`): payment date + 30 days; Saturday jumps
  straight to Monday, Sunday or a holiday moves one day, re-checked each step since a
  shift can land on another holiday or weekend; bounded by `MaxIterations`.
- **Holidays.** Fixed-date Serbian holidays are seeded for the current local year through
  the next three; variable-date holidays (Orthodox Easter, Labour Day) must be imported
  from the web.
- **Missing `Date` header.** MimeKit returns `DateTimeOffset.MinValue`; the sync uses the
  Unix epoch as a stable sentinel so the report name is deterministic across replays.
- **UI parsing.** `NullableDateOnlyConverter` parses with the invariant culture to match the
  ISO `yyyy-MM-dd` it emits, so the round trip does not depend on the OS culture.

## Consequences

Tests that pin time use `FixedTimeProvider` with an explicit local zone; boundary cases
(23:30 UTC on New Year's Eve, DST) are covered in `TimeProviderExtensionsTests` and the
dashboard and import handler tests.
