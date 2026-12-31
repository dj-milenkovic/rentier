# 0003. Exchange-rate resolution

- Status: Accepted
- Date: 2026-12-17

## Context

Serbian tax law converts foreign income at the NBS middle rate for the income date. A wrong
rate is a wrong filing, and an outage must never be mistaken for "no rate exists".

## Decision

The rules themselves are in the [Exchange rates](../../.claude/skills/rentier-tax-rules/SKILL.md#exchange-rates)
section of the `rentier-tax-rules` skill; this ADR records the reasoning behind them.

**Authority and fallbacks (`ExchangeRateResolver`)**
- NBS is authoritative for every currency it publishes (`NbsCurrencies`). Broker statement
  rates are a fallback **only** for currencies NBS does not publish
  (`UNSUPPORTED_CURRENCY`). Any other failure (NBS unreachable, no rate within the
  look-back) surfaces; it never switches to the broker's rate.
- Only a confirmed "NBS formed no list on this date" may fall back. NBS confirms it on the
  page: the list in force was formed on an earlier date. The walk-back asks NBS about every
  earlier calendar day within `RateLookback.DefaultMaxLookbackDays`. It never consults the
  holiday calendar or the weekend rule. Evidence: on 2025-01-07 NBS showed the list formed on
  3.1, so it formed none on Monday 6.1, which is not a public holiday. Any other failure,
  notably NBS being unreachable, means the exact-date rate may well exist, so walking back
  would apply the wrong rate.
- A list is used only for the date it was formed on. The list in force on a later date is
  never used or cached for that date. Considered and rejected: honouring the list in force
  directly in the resolver (one request for a weekend). The owner requires a rate from a list
  dated for the requested date.
- Walk-back applies only to a past date, or to today when NBS formed no list for it and
  today is not a working day (#201). A future date cannot have income yet, and today's list
  may simply not be out yet.
- During the walk-back, a candidate whose rate could not be determined stops the walk;
  skipping it would silently apply an even older rate.
- A broker cross-rate pivots through the statement's base currency (every statement row
  quotes against it; the income-date row decides should a statement ever mix). Both legs
  must be from the same date, the date whose NBS pivot rate applies (the income date, or the
  earlier date the walk-back reached). A statement without such a row fails with
  `CROSS_RATE_DATE_MISMATCH`; a rate from another date is never substituted.
- The fetcher error codes that mean "source could not be reached or read right now"
  (`NBS_HTTP_ERROR`, `NBS_SCRAPE_ERROR`) map to `RATE_SOURCE_UNAVAILABLE`. The resolver's
  retry and fallback decisions key off these codes, so adapters must use the
  `ErrorCodes` constants, never literals.

**Fetching**
- `NbsWebScraper` is the only rate source: the NBS web app (`IndexByDate`,
  `ExchangeRateListTypeID=3`, the official middle rate). The former NBS XML service answered
  404 in production, so every cached rate already came from the web app. The XML fetcher and
  the composite wrapper are gone (#273, #292). Values are unaffected: the type-1 buying/selling
  mean equals the type-3 middle on every captured date.
- A response is an NBS results page for the request only if `form#searchParamForm` exists,
  `input#Date` echoes the requested date (`d.M.yyyy.`) and the selected list type is `3`. This
  uses element ids and attribute values only, never heading text, so the page language (sr-Cyrl
  without cookies) cannot change the outcome. Anything else is `NBS_SCRAPE_ERROR`.
- The formation date is the single `d.M.yyyy.` date in the `h6` headings. A list formed before
  the requested date means NBS formed no list on it: `RATE_NOT_FOUND`, no row is evaluated and
  nothing is cached. A formation date after the requested date is `NBS_SCRAPE_ERROR`.
- A results page without a table is NBS refusing the date (a future date, or before
  2002-05-15). For a date on or after the local today that is `RATE_NOT_FOUND`; for a past
  date it is an anomaly and `NBS_SCRAPE_ERROR`. The validation text is Cyrillic and
  culture-dependent, so it is not read.
- Columns are not recognised by heading text, so the layout is checked by content: a supported
  currency's row must carry its ISO 4217 numeric code in the second column, otherwise it is
  unreadable. Without this, swapping the numeric code and unit columns divided EUR by 978.
- Rows are `tbody tr` with exactly five `td` and a three-letter code. The unit must be a
  positive integer. The middle rate is read strictly: digits, optionally followed by one comma and digits (a leading sign is tolerated, a non-positive value is rejected), with no grouping,
  exponent or symbol, and never through the OS culture. The old `sr-Latn-RS` with
  `NumberStyles.Any` read `117.2320` as 1 172 320 (#273). The requested currency must have
  exactly one readable row, otherwise `NBS_SCRAPE_ERROR`; a bad row for another currency does
  not block it. `NbsWebScraper` stores the published middle / unit, unrounded (#226).
- Scraping third-party HTML fails in ways that cannot be enumerated (markup changes,
  number formats), so everything except cancellation becomes `NBS_SCRAPE_ERROR`, which the
  resolver treats as "source unavailable".
- A `TaskCanceledException` from `HttpClient` is a timeout unless the caller cancelled;
  caller cancellation propagates instead of becoming `NBS_HTTP_ERROR`.

**Caching**
- Only on success is the list cached, in one batch (`SaveBatchAsync`): every unique, readable
  row for a currency in `NbsCurrencies`, dated the list's formation date, which equals the
  requested date. A cache write failure is non-fatal: the fetched rate is still returned.
  `NbsWebScraper` treats every exception except cancellation as such a failure.
- Only rows marked `FromDatedList` are served (migration `0020_ExchangeRateCacheDatedList`).
  Earlier versions stored the list in force under the requested date: a weekend row would be
  reported as that day's list and could break a cross-rate date match, and a row fetched before
  NBS formed the day's list could hold the previous day's value. Such rows are kept, ignored,
  and overwritten by the next successful fetch of the date. The cost: a date cached only by an
  earlier version needs NBS to be reachable once more.
- `SaveBatchAsync` loads all existing rows for the date in one query instead of N round
  trips.

## Consequences

`ExchangeRateResolverTests`, `ExchangeRateResolverTodayTests`,
`ExchangeRateResolverCrossRateTests`, `CrossRateSynthesisTests`, `NbsRatePageTests`,
`NbsWebScraperTests` and `NbsRateResolutionTests` pin these rules.

Fixtures under `tests/Rentier.Infrastructure.Tests/ExchangeRates/Fixtures` are public NBS pages
captured on 2026-12-26, with the antiforgery input, scripts and stylesheet links removed. Real
captures: `nbs-middle-2024-01-15`, `nbs-middle-2024-01-13` (formed 12.1), `nbs-middle-2024-02-15`
(formed 14.2) and the error page. Derived: `nbs-middle-2024-01-12` (the 13.01 capture with
`input#Date` set to 12.1.2024.) and `nbs-middle-2024-02-14` (the 15.02 capture with 14.2.2024.),
and the two refusal pages. The refusal pages are hand-derived: no real list-type-3 refusal page was captured, so
they are the captured list-type-1 refusal pages (future 2031-01-01 and before-2002 1990-01-01) with the
selected list type edited from 1 to 3.

Amended (#273, #292): single web-app source on list type 3, strict number parsing, a list used
only for the date it was formed on, and a walk-back over every calendar day.
