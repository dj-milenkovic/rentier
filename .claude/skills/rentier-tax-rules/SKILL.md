---
name: rentier-tax-rules
description: >
  Serbian PP-OPO tax domain rules exactly as Rentier implements them: the 15% tax
  computation with per-step rounding, the foreign withholding-credit cap, NBS
  exchange-rate application, the +30-day filing deadline shifted past weekends and
  Serbian holidays, and the Init→Filed→Paid lifecycle. Make sure to use this skill
  whenever a task touches tax computation, exchange rates, filing deadlines,
  withholding, how holidays affect deadline math, filing status transitions, IBKR
  income parsing, or PP-OPO XML export — even indirectly ("this amount looks wrong",
  "why is the deadline a Monday?", "add a field to the export") — and before
  answering any question about how Rentier calculates tax. Does NOT apply to
  Holiday settings page UI/CRUD bugs (adding, editing, or deleting holiday entries)
  that don't touch the deadline calculation itself. Financial correctness is the
  project's top priority: treat every change in these areas as safety-critical.
---

# Serbian PP-OPO Tax Rules (as implemented)

This skill states the tax rules **as the code implements them**, so you can change
tax-adjacent code without re-deriving the rules — and so you notice when a change
would silently alter a filed amount. If code and this skill disagree, the code is the
source of truth: figure out which one is wrong, fix it, and keep them in sync.
User-facing documentation lives in `docs/en-US/TAX-OVERVIEW.md`; update it whenever observable
behavior changes.

## Key files

| Concern | File |
|---|---|
| Income event → filing (rate, tax, deadline, duplicate rule) | `src/Rentier.Application/Filings/IncomeEventFiler.cs` |
| Tax computation | `src/Rentier.Domain/Services/TaxCalculationService.cs` |
| Deadline calculation | `src/Rentier.Domain/Services/FilingDeadlineCalculator.cs` |
| Holiday calendar | `src/Rentier.Domain/ValueObjects/HolidayConf.cs`, `Entities/PublicHoliday.cs`, `Services/HolidayCalendarCoverage.cs`; import: `src/Rentier.Application/Services/HolidayCalendarProvider.cs`, `src/Rentier.Infrastructure/Scraping/TimeAndDateHolidayScraper.cs` |
| Filing lifecycle | `src/Rentier.Domain/Services/FilingLifecycle.cs`, `Entities/Filing.cs`, `Enums/FilingStatus.cs` |
| Computation result | `src/Rentier.Domain/ValueObjects/FilingInfo.cs` |
| Exchange-rate policy (walk-back, cross-rate) | `src/Rentier.Application/Services/ExchangeRateResolver.cs` |
| NBS exchange rates | `src/Rentier.Infrastructure/ExchangeRates/NbsWebScraper.cs`, `NbsRatePage.cs`; walk-back window `src/Rentier.Domain/Services/RateLookback.cs`; currency list `src/Rentier.Application/Common/NbsCurrencies.cs` |
| IBKR CSV parsing | `src/Rentier.Infrastructure/Parsing/IbkrCsvParser.cs` |
| PP-OPO XML export | `src/Rentier.Infrastructure/Serialization/PpOpoXmlSerializer.cs` |
| User documentation | `docs/en-US/TAX-OVERVIEW.md` |

## The computation (order and rounding are load-bearing)

`TaxCalculationService.Calculate(input, rate)` computes, in this exact order (the
caller resolves the rate; WHT is always in the income currency, so the same rate applies):

```
1. grossIncomeRsd      = Round2(incomeAmount × rate.RateToRsd)
2. whtPaidRsd          = Round2(whtAmount × rate.RateToRsd)     // 0 when no WHT
3. grossTaxPayableRsd  = Round2(grossIncomeRsd × 0.15m)
4. taxPayableRsd       = Max(grossTaxPayableRsd − whtPaidRsd, 0m)
```

where `Round2(v) = Math.Round(v, 2, MidpointRounding.AwayFromZero)`.

Rules that must never be "simplified" away — the exported XML values go on legal tax
filings, so a fraction of a dinar of drift is a wrong filing, not a cosmetic diff:

- **Each step rounds before the next.** Do not refactor into one unrounded
  expression; the filed amounts are defined on the rounded intermediates.
- **The withholding credit is capped**: `taxPayableRsd` floors at `0m`. Foreign WHT
  at or above 15% means zero Serbian tax due — never a negative amount or a refund.
- **WHT currency must equal income currency**, otherwise `DomainException`; so must the
  rate's currency.
- Inputs are validated: non-negative amounts, non-empty paying entity and currencies.
  A missing exchange rate is a `DomainException` — never a guessed or interpolated rate.
- All amounts are `decimal`, all dates `DateOnly` — no exceptions, ever.

**Worked example** (US dividend under the 10% treaty rate): $100 gross at NBS rate
108.50 → gross income 10,850.00 RSD → gross tax 1,627.50 RSD → WHT $10 = 1,085.00 RSD
→ **tax due 542.50 RSD**.

**Edge case:** WHT at or above 15% → tax due 0.00 RSD, but the filing is still
created and must still be submitted (informational filing obligation).

## Filing deadline

`FilingDeadlineCalculator.CalculateDeadline`:

- Deadline = income date + **30 calendar days**, then advanced to the first **working
  day**: Saturday → +2 days, Sunday → +1, configured holiday → +1, re-checking after
  each step (a shift can land on another holiday or weekend).
- Working day = `HolidayConf.IsWorkingDay`: not Saturday, not Sunday, not a configured
  holiday. The rate walk-back does not use it: it asks NBS about every earlier calendar day (`RateLookback`).
- Gives up after 14 iterations with `DomainException` (guard against a misconfigured
  calendar marking everything as holiday).
- Serbian holidays are **imported from the web** (timeanddate.com, `IHolidayImporter`), never
  hardcoded or computed — Orthodox Easter and the Sunday→next-working-day observed days move
  every year (issue #197). `IHolidayCalendarProvider` imports any year a calculation needs
  (`HolidayCalendarCoverage.YearsFor`: income date − 10 days through + 30 + 28 days) that is not
  in `HolidayImportedYears`; startup imports the current and next year in the background.
- **A missing year blocks the calculation** (`HOLIDAYS_UNAVAILABLE`): a statement is deferred
  (`Report.RecordPostponement`, `FailedAttemptKind.Postponed`) and retried by every later run
  **without** using up `MAX_PROCESSING_ATTEMPTS` (unlike `RATE_SOURCE_UNAVAILABLE`), so an offline
  period never moves it to Error; a manual entry is refused. Never compute a filing on a calendar
  with a missing year — its holidays would count as working days.
- A year is marked imported only if **every** holiday row of its page was read (date, a weekday
  matching that date in the requested year, name, type); one unreadable row fails the whole year.
- The Holidays page save is refused (`HOLIDAY_SAVE_STALE`) when the stored rows changed since the
  page loaded them (`HolidayRevision`), so it cannot delete rows a background import added.
- `PublicHoliday.Source` is `Web` or `Manual`. An import adds only dates not stored yet and never
  changes a `Manual` row (user-entered or edited on the Holidays page, or stored before 0019).

Examples: income 2024-03-01 → raw 2024-03-31 (Sunday) → **2024-04-01**; income
2024-01-16 → raw 2024-02-15 (Thursday, holiday) → 02-16 (holiday) → 02-17 (Saturday) → **2024-02-19**.

## Exchange rates

- The **NBS middle rate for the income date** is authoritative. Rates are fetched
  per-date, cached in SQLite, and a cached date is never refetched (rows stored before migration
  `0020` are ignored and fetched once more).
- For dates on which NBS formed no list, the rate from the nearest earlier date on which it did
  applies; that date is found by asking NBS about each earlier calendar day, never from the
  calendar. A list is used only for the date NBS formed it on.
- Rates are read strictly from the NBS web app (list type 3, the official middle rate): a value
  that is not a plain comma-decimal positive number is never used or stored, and neither is a
  supported currency's row without its ISO numeric code in the second column.
- An unreadable NBS page or rate means `RATE_SOURCE_UNAVAILABLE`: the report defers and retries.
- **Walk-back only for dates that will never get their own list** (issue #201): a past
  date, or today when today is not a working day. A future date → `RATE_NOT_FOUND`
  (no walk-back); today on a working day with no list yet → `RATE_SOURCE_UNAVAILABLE`
  (the report defers and retries). Manual entry rejects a future income date up front
  with `DATE_IN_FUTURE` (`IncomeEvent.FromManualEntry`, local "today" from `TimeProvider`).
- IBKR statement rates are a **fallback only**, for currencies NBS does not publish:
  `ExchangeRateResolver` applies them only when NBS answers `UNSUPPORTED_CURRENCY`
  (never on `RATE_NOT_FOUND` after the walk-back). The cross-rate is the statement's
  `FromCurrency→ToCurrency` rate × the NBS rate of `ToCurrency` (the account base
  currency, not necessarily USD), and the filing's provenance is
  `ExchangeRateSourceType.CrossRate`. **Both legs share one date** (issue #199): the
  broker row must be dated on the NBS pivot rate's `SourceDate` (the income date, or the
  earlier date the walk-back reached). No such row → `CROSS_RATE_DATE_MISMATCH`; a
  broker rate from any other date is never used.
- No rate available at all → a processing error surfaced to the user. Never
  substitute, guess, or interpolate a rate.
- **"Not published" ≠ "could not be fetched."** `ExchangeRateResolver` walks back
  only past dates NBS confirms have no rate (`RATE_NOT_FOUND`). A transient source
  failure (`NBS_HTTP_ERROR`, `NBS_SCRAPE_ERROR`) on the income date or any walk-back
  date stops the lookup with `RATE_SOURCE_UNAVAILABLE` — falling back would apply a
  wrong rate. The IBKR cross-rate is not used in that case either.
- `ProcessReportsCommandHandler` treats `RATE_SOURCE_UNAVAILABLE` as temporary: the
  whole report is deferred (nothing committed), the attempt is recorded on the
  report (`ProcessingAttempts`, `LastProcessingError`), and it is retried by the
  next run; after `MAX_PROCESSING_ATTEMPTS` (3) failures it moves to Error.

## Income scope

- Only the **"Dividends"** and **"Interest"** IBKR Activity Statement sections
  produce income events; every other section is ignored.
- **Each income event = one separate PP-OPO filing** (20 dividends → 20 filings).
- Debit interest (margin interest paid to IBKR) is imported for completeness but
  **never creates a filing** — it is not taxable income.
- **Withholding is paired by the parser** (`IbkrCsvParser`): a dividend's WHT on
  (entity, date, currency); WHT whose description mentions "Credit Interest" onto the
  credit interest on (currency, date). Unpairable WHT is a `WHT_UNMATCHED` /
  `WHT_CURRENCY_MISMATCH` diagnostic, never silently dropped.
- **Reversals are netted, then validated** (issue #187). Dividend rows sum signed per
  (entity, date, currency) and credit-interest rows sum signed per (currency, date) — a
  negative credit-interest row lowers the month's interest (debit interest keeps
  `Math.Abs`). WHT rows add `-amount`, so a positive WHT row (a reversal) reduces the
  credit. After pairing: net dividend / credit interest < 0 → `DIVIDEND_NET_NEGATIVE` /
  `INTEREST_NET_NEGATIVE` (Error); net 0 → `DIVIDEND_NET_ZERO` / `INTEREST_NET_ZERO`
  (Warning, no filing) or `WHT_WITHOUT_INCOME` (Error) if WHT remains; net WHT < 0 → `WHT_NET_REFUND` (Error). Each drops the event. Amounts parse
  with a leading sign, decimal point and thousands separators only — parentheses,
  currency symbols, exponents and trailing signs are `ROW_AMOUNT_INVALID`.
- **Row diagnostics fail the event.** A parse diagnostic with `ParseSeverity.Error`
  (lost income: bad amount/date, unpaired WHT) counts as a failed event, so the report
  ends `PartialError`/`Error`, never `Processed`. FX-rate rows are `Warning`s. An `Interest,Data`
  row is handled in this order: a total row (description starts with "Total") is skipped silently;
  fewer than 6 fields → `ROW_TOO_SHORT` (Error); a description that is neither credit nor debit
  interest → `INTEREST_TYPE_UNKNOWN` (Error, not imported, message quotes no statement content).
- **Duplicate/correction guard** (`IncomeEventFiler.FileAsync`, used by statement
  imports *and* manual entry): before creating a filing, all existing filings for the
  same `IncomeEventKey` — `(taxpayer, income type, paying entity, income date, currency)` —
  are fetched via `IFilingRepository.GetByIncomeEventAsync` (paying entity and currency
  compared case-insensitively, ASCII). Currency is part of the key (issue #186): USD and EUR
  interest from IBKR on one date are two filings. `Filing.IncomeCurrency` is null on filings
  created before migration 0017; such a filing matches every currency, so re-imports of old
  statements stay idempotent. Same gross RSD **and same withholding RSD** → already filed; an import skips silently (idempotent
  re-import), a manual entry is refused as `FILING_CREATE_DUPLICATE`. Different gross
  **or withholding** RSD → a correction (e.g. broker reversal + re-book); **no filing is created** and
  `FILING_CORRECTION_DETECTED` is surfaced for manual review — never silently create a
  second filing or mutate the existing one. Any withholding change counts, even when tax payable is
  unchanged: the withholding credit is a filed field.

## Filing lifecycle

`FilingStatus`: `Init(0) → Filed(1) → Paid(2)`, enforced by `Filing` in the Domain.
Transitions are strictly sequential — no skipping Init → Paid, no going backwards —
and invalid transitions throw `DomainException` (never a silent no-op). The rules live
in `FilingLifecycle` (`NextStatus`, `AcceptsPaymentReference`, `IsOutstanding`); UI and
queries read them from there. A payment reference can only be set once the filing is
Filed (clearing is always allowed) — issue #65.

Deadlines are computed and stored when a filing is created; changing the holiday
calendar later does not recompute existing filings' deadlines.

## Change checklist (safety-critical)

Before merging any change in these areas:

1. **Unit tests for every behavioral change**, including: rounding boundaries
   (`.005` midpoints must round away from zero), zero WHT, WHT above the cap,
   currency-mismatch rejection, and deadline chains (raw deadline on Saturday →
   Monday holiday → Tuesday).
2. **Never change the rounding mode, precision, the 15% rate, or the 30-day period
   without explicit user sign-off** — these are legal parameters, not tunables.
3. Keep `docs/en-US/TAX-OVERVIEW.md` (user docs) and this skill consistent with the code.
4. Follow `.claude/skills/rentier-unit-tests` for test structure; tax and deadline
   tests are pure Domain tests — no mocks, no I/O.
