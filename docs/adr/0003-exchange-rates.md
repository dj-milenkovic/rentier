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
- Only a confirmed "no rate published for this date" (weekend or holiday) may fall back
  to an earlier business day. Any other failure, notably NBS being unreachable, means the
  exact-date rate may well exist, so walking back would apply the wrong rate.
- Walk-back applies only to a past date, or to today when NBS never publishes on it
  (weekend or holiday). A future date cannot have income yet, and today's list may simply
  not be out yet.
- During the walk-back, a candidate whose rate could not be determined stops the walk;
  skipping it would silently apply an even older rate.
- A broker cross-rate pivots through the statement's base currency (every statement row
  quotes against it; the income-date row decides should a statement ever mix). Both legs
  must be from the same date, the date whose NBS pivot rate applies (the income date, or the
  business day the walk-back reached). A statement without such a row fails with
  `CROSS_RATE_DATE_MISMATCH`; a rate from another date is never substituted.
- The fetcher error codes that mean "source could not be reached or read right now"
  (`NBS_HTTP_ERROR`, `NBS_SCRAPE_ERROR`) map to `RATE_SOURCE_UNAVAILABLE`. The resolver's
  retry and fallback decisions key off these codes, so adapters must use the
  `ErrorCodes` constants, never literals.

**Fetching**
- `CompositeExchangeRateFetcher` falls back from the NBS XML service to the NBS web app
  only on HTTP or parse errors, never on `RATE_NOT_FOUND` or `UNSUPPORTED_CURRENCY`.
- The NBS XML URL date must be `MM/dd/yyyy` formatted with `CultureInfo.InvariantCulture`:
  `/` in a format string is the culture's date separator, which on Serbian/European
  locales becomes `.` and NBS rejects the request. The web app uses `dd.MM.yyyy.` and
  Serbian number formatting (comma decimals).
- XML is read by `LocalName` to avoid namespace-binding fragility. "No entries"
  (weekend/holiday) and "no supported rate among the entries" both surface as
  `RATE_NOT_FOUND`.
- Scraping third-party HTML fails in ways that cannot be enumerated (markup changes,
  number formats), so everything except cancellation becomes `NBS_SCRAPE_ERROR`, which the
  resolver treats as "source unavailable".
- A `TaskCanceledException` from `HttpClient` is a timeout unless the caller cancelled;
  caller cancellation propagates instead of becoming `NBS_HTTP_ERROR`.

**Caching**
- All rates for a date are cached in one batch (`SaveBatchAsync`). A cache write failure
  (`DbUpdateException`, `InvalidOperationException`) is non-fatal: the fetched rates are
  still returned, from the parsed batch, not re-queried. Any other exception, including
  cancellation, propagates.
- `SaveBatchAsync` loads all existing rows for the date in one query instead of N round
  trips.

## Consequences

`ExchangeRateResolverTests`, `ExchangeRateResolverTodayTests`,
`ExchangeRateResolverCrossRateTests` and `CrossRateSynthesisTests` pin these rules.
