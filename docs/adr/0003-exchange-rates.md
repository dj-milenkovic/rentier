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
  (weekend/holiday) surfaces as `RATE_NOT_FOUND`; so does a web app page whose table has no
  rows (weekend or holiday; `NbsWebScraper`).
- Known gap, tracked in #292: a response that does list entries (XML) or rows (web app), but
  none of which parses into a supported rate, is also returned as `RATE_NOT_FOUND`
  (`NbsExchangeRateFetcher`, `NbsWebScraper`). So are web app rows that all fail the
  scraper's six-cell test (a markup change) and a page with no rates table. The resolver
  reads that as a confirmed "no rate published" and can walk back to an earlier business
  day's rate. This conflicts with the Authority bullet above (only a confirmed no-rate may
  fall back), because an unreadable list is not a confirmed no-rate. Do not read the
  behaviour as a decision. The related parsing issue, a rate accepted with the wrong
  magnitude, is #273. The rule itself is in
  [Exchange rates](../../.claude/skills/rentier-tax-rules/SKILL.md#exchange-rates).
- The NBS web app lists buying and selling rates, not the middle rate, so `NbsWebScraper`
  takes their arithmetic mean and deliberately does not round it: averaging two 4-decimal
  values can add a fifth decimal, and that exact mean is what gets stored. The XML path
  stores NBS's published `Middle_Rate / Unit`, also unrounded. `NbsWebScraperTests` pin this
  (#226). Which rate applies to a filing is in
  [Exchange rates](../../.claude/skills/rentier-tax-rules/SKILL.md#exchange-rates).
- Scraping third-party HTML fails in ways that cannot be enumerated (markup changes,
  number formats), so everything except cancellation becomes `NBS_SCRAPE_ERROR`, which the
  resolver treats as "source unavailable".
- A `TaskCanceledException` from `HttpClient` is a timeout unless the caller cancelled;
  caller cancellation propagates instead of becoming `NBS_HTTP_ERROR`.

**Caching**
- All rates for a date are cached in one batch (`SaveBatchAsync`). A cache write failure
  is non-fatal: the fetched rates are still returned, from the parsed batch, not re-queried.
  `NbsExchangeRateFetcher` treats `DbUpdateException` and `InvalidOperationException` as such
  a failure and lets any other exception, including cancellation, propagate; `NbsWebScraper`
  treats every exception except cancellation as such a failure.
- `SaveBatchAsync` loads all existing rows for the date in one query instead of N round
  trips.

## Consequences

`ExchangeRateResolverTests`, `ExchangeRateResolverTodayTests`,
`ExchangeRateResolverCrossRateTests` and `CrossRateSynthesisTests` pin these rules.
