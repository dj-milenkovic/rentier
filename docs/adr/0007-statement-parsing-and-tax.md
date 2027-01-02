# 0007. Statement parsing and tax computation

- Status: Accepted
- Date: 2026-12-17

## Context

IBKR activity statements are ragged CSV (every section has its own column count), contain
reversals and re-bookings, and are the only source of the user's income. The tax rules
themselves are documented in the `rentier-tax-rules` skill; this ADR records the
implementation decisions around them.

## Decision

**Parsing (`IbkrCsvParser`)** (scope, pairing, netting and diagnostics:
[Income scope](../../.claude/skills/rentier-tax-rules/SKILL.md#income-scope))
- The CSV reader options (`ReaderOptions`) are pinned explicitly (separator, no header
  row, field-count mismatch allowed, invariant culture) because statements are ragged: a library default must never
  silently reshape the statement. A reader that auto-detects the separator would split the file on `;`.
- Withholding is paired onto the income events in the parser, in one place, so consumers
  never re-match it. Unpaired withholding is an `Error` diagnostic, never dropped.
- Net amounts are final only after pairing: a reversal row (negative dividend, positive
  withholding) may cancel an earlier row of the same event. A reversal of a dividend paid in
  an earlier statement is never a negative filing.
- Credit interest keeps its sign: a negative row is a reversal or adjustment that nets
  against the month's income. Debit interest is a cost, never filed, stored as a magnitude.
- FX rate rows only feed the cross-rate fallback; a bad FX row loses no income (an event
  that then lacks a rate fails visibly on its own), so it is a warning. Custom statements use
  a 4-column FX layout; `IbkrCsvParser.ParseExchangeRates` skips those short rows on purpose,
  not as an error (`IbkrCsvParserTests` pin it): they carry no date and no to-currency, so they
  could never meet the same-date rule for a cross-rate ([Exchange rates](../../.claude/skills/rentier-tax-rules/SKILL.md#exchange-rates)).
- The ticker is the text before an ISIN (`AAPL(US0378331005) Cash Dividend`); the ISIN
  regex has a match timeout so a pathological description fails as `PARSE_EXCEPTION`
  instead of stalling the import.
- An Interest data row that is short or is neither credit nor debit is an Error diagnostic
  (`ROW_TOO_SHORT`, `INTEREST_TYPE_UNKNOWN`), so lost income is never skipped silently. Total rows
  are checked before length so short total rows stay silent. The message quotes no statement
  content. Dividend and withholding row ordering is unchanged.
- The "Account Information" section is metadata, not income: it creates no event, and a file with only
  that section is still `INVALID_FORMAT`. Its section, row-type and field names are compared after
  trimming, because an account row missed over a stray space would be a silent acceptance (#254).
- Ids are read only from the `Account` and `Accounts Included` fields. Every other field (name, alias,
  type) is ignored: a user chooses the alias, so a matching one must not pass a statement that names no
  account, and one shaped like an id must not reject a correct statement.
- Those two rows must list account ids. A row that is blank, truncated before its value, without an id,
  or with a word that is neither an id nor a plain description, is put in
  `StatementParseResult.UnreadableAccountRows`. A plain description is ASCII letters only, without three
  X in a row, and not a bare account prefix (what remains of `U-------`); bullets, look-alike letters and
  `UXXXXXXX` are treated as a hidden account.
- Every cell from the value to the end of the row is read, because an unquoted list of accounts spills
  into the next columns. `BrokerAccountId` decides which words are ids. Only the row number of
  unreadable text is kept, never the text, and it is not a parse error, because no income was lost and
  an importer without expected accounts must not be affected.
- Confirmed from a real single-account statement: the row `Account Information,Data,Account,<id>`, in
  which IBKR hides the middle digits (`U***4567`). `Accounts Included`, the other fields and the whole
  **consolidated** layout are not confirmed. The test fixtures are synthetic. The settings help and the
  guides therefore promise the check only for single-account statements, until a real consolidated
  statement is covered by a test.
- **Known limits.** An account is missed, and the statement can be accepted beside an expected account,
  if it is named outside this section, in a field with any other name (also `Account ID` or `Account:`),
  or hidden with separators alone (`-------`) or with letters other than X. In the other direction, a
  digit, a full stop, a non-ASCII letter or a bare account prefix in a description, such as
  `(Custom Consolidated 2)` or `(J. Smith)`, rejects the statement; that fails safe. An importer without
  expected accounts is unaffected by all of this ([0002](0002-report-processing.md)).
- `IbkrExchangeRate` (FromCurrency → statement base currency) is deliberately separate from
  the domain `ExchangeRate` (rate to RSD from NBS).

**Tax (`Filing`, `TaxCalculationService`)** (the formula, rounding and cap:
[The computation](../../.claude/skills/rentier-tax-rules/SKILL.md#the-computation-order-and-rounding-are-load-bearing))
- Each step is rounded to two decimals, midpoints away from zero, before the next step uses
  it (the gross tax is computed from the *rounded* gross income).
- Foreign withholding can legitimately exceed the Serbian 15% (over-withholding). The
  credit is capped at the gross tax, so the payable amount clamps to zero.
- The withholding/income currency match is only enforced when withholding was withheld.
- The non-negative guard in `TaxCalculationService.Calculate` runs on the raw input amounts,
  before rounding, so a tiny negative amount that would round to `0.00` RSD is still
  rejected; every downstream non-negative check would otherwise accept it.

**Export (`PpOpoXmlSerializer`, `ExportFilingCommandHandler`)**
- The XML declaration says `UTF-8` in upper case (custom encoding).
- Field 3.3 "Ostalo" comes from the filing's own `PaymentNotes`, a snapshot taken when the
  filing was created, so re-exporting it never changes with the importer's current notes or
  with the importer or report being deleted. Only the user changes a saved filing's notes (see
  "Editing payment notes"). Blank notes fall back to
  `PpOpoDefaults.DEFAULT_PAYMENT_NOTES`, because `NacinIsplate` is always 3 ("other") and
  3.3 must not be empty (#202).
- Free-text fields (full name, address, phone, e-mail, payment notes) are checked against the
  XML 1.0 character set before writing. The first offending field in document order fails the
  export with `FILING_EXPORT_INVALID_CHARACTER_<FIELD>`, and the Filings page names the field.
  Text is never stripped or altered, so the exported file always matches the stored data. DEL
  and C1 controls are valid XML 1.0 and are written unchanged (#274).

**Editing payment notes (`Filing.EditPaymentNotes`, `FilingLifecycle.AcceptsPaymentNotesEdit`, #347)**

| Status | Stored notes empty or valid | Stored notes hold a character XML 1.0 cannot carry |
|---|---|---|
| `Init` | editable | editable |
| `Filed` | locked | editable |
| `Paid` | locked | editable |

- `Filed` and `Paid` are repair only: the notes are part of a declaration already submitted, so
  they change only when the stored text cannot be exported at all. Once repaired the text is
  valid, so the filing locks again. The rule reads the stored notes, never the new text.
- One check, `XmlText.IndexOfInvalidCharacter`, decides what can be saved (profile, importer
  notes, filing notes) and what can be exported, so the two cannot disagree (#334).
- Data stored by older versions still loads. A statement import copies stored importer notes
  even when they hold such a character: refusing would leave income without a filing and its
  deadline untracked. Export is refused until the notes are repaired.

## Consequences

Any change here is safety-critical: consult `rentier-tax-rules` and keep
`TaxCalculationServiceTests`, `IbkrCsvParserTests` and the PP-OPO snapshot tests green.
