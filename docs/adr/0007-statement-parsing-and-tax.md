# 0007. Statement parsing and tax computation

- Status: Accepted
- Date: 2026-11-30

## Context

IBKR activity statements are ragged CSV (every section has its own column count), contain
reversals and re-bookings, and are the only source of the user's income. The tax rules
themselves are documented in the `rentier-tax-rules` skill; this ADR records the
implementation decisions around them.

## Decision

**Parsing (`IbkrCsvParser`)**
- The CSV reader options are pinned explicitly (separator, no header row, field-count
  mismatch allowed, invariant culture)
  because statements are ragged: a library default must never silently reshape the
  statement. A reader that auto-detects the separator would split the file on `;`.
- Withholding is paired onto the income events in the parser, in one place, so consumers
  never re-match it. Unpaired withholding is an `Error` diagnostic, never dropped.
- Net amounts are final only after pairing: a reversal row (negative dividend, positive
  withholding) may cancel an earlier row of the same event. A reversal of a dividend paid in
  an earlier statement is never a negative filing.
- Credit interest keeps its sign: a negative row is a reversal or adjustment that nets
  against the month's income. Debit interest is a cost, never filed, stored as a magnitude.
- FX rate rows only feed the cross-rate fallback; a bad FX row loses no income (an event
  that then lacks a rate fails visibly on its own), so it is a warning.
- The ticker is the text before an ISIN (`AAPL(US0378331005) Cash Dividend`); the ISIN
  regex has a match timeout so a pathological description fails as `PARSE_EXCEPTION`
  instead of stalling the import.
- `IbkrExchangeRate` (FromCurrency → statement base currency) is deliberately separate from
  the domain `ExchangeRate` (rate to RSD from NBS).

**Tax (`Filing`, `TaxCalculationService`)**
- Each step is rounded half-up to two decimals: gross income, then gross tax from the
  *rounded* gross, then withholding, then the payable amount.
- Foreign withholding can legitimately exceed the Serbian 15% (over-withholding). The
  credit is capped at the gross tax, so the payable amount clamps to zero.
- The withholding/income currency match is only enforced when withholding was withheld.
- An input that rounds to `0.00` RSD from a negative amount is rejected by the input guard;
  every downstream non-negative check would otherwise accept it.

**Export (`PpOpoXmlSerializer`, `ExportFilingCommandHandler`)**
- The XML declaration says `UTF-8` in upper case (custom encoding).
- Field 3.3 "Ostalo" comes from the importer's notes for report-backed filings and from the
  filing's own notes for manual ones.

## Consequences

Any change here is safety-critical: consult `rentier-tax-rules` and keep
`TaxCalculationServiceTests`, `IbkrCsvParserTests` and the PP-OPO snapshot tests green.
