# Serbian PP-OPO Tax Overview

This document explains the Serbian passive income tax rules that Rentier applies. It is provided for informational purposes only.

> **Disclaimer:** This is not tax advice. Serbian tax law is subject to change. Always verify your obligations with a licensed Serbian tax advisor or the Tax Administration (Poreska uprava).

---

## What Is PP-OPO?

**PP-OPO** is the tax filing used by Serbian residents to self-report and pay tax on passive income received from abroad. The abbreviation refers to "Poreska prijava za porez po odbitku" — the document filed by the income recipient when the foreign payer (e.g. a broker) does not calculate and withhold Serbian tax.

This filing applies when Serbian residents receive:
- **Dividends** from foreign companies (e.g. via Interactive Brokers)
- **Interest income** from foreign financial institutions

Every individual payment — whether a dividend or an interest credit — requires a separate PP-OPO filing.

---

## Income Types Rentier Handles

| Income type | IBKR CSV section | Serbian tax treatment |
|---|---|---|
| **Dividends** | `Dividends` | Taxable at 15%; foreign WHT reduces the Serbian tax due |
| **Credit interest** | `Interest` (Credit Interest rows) | Taxable at 15%; foreign WHT may apply |

> **Debit interest** (interest you pay to IBKR on margin, for example) is imported from the statement but does not create a tax filing — it is not taxable income. Confirm this with your tax advisor.

---

## Tax Rate

The Serbian tax on passive income from capital is **15%** of the gross amount, converted to Serbian dinars (RSD).

```
Serbian tax = gross income (RSD) × 15%
```

---

## Foreign Withholding Tax Credit (WHT)

Most countries withhold a **withholding tax (WHT)** at source before the funds reach your account. Serbia lets you credit this foreign tax against your domestic tax liability, so you don't pay tax twice on the same income.

Credit formula:

```
Serbian tax due = max(gross Serbian tax − WHT in RSD, 0)
```

- The credit cannot exceed the computed Serbian tax.
- If the foreign rate is ≥ 15%, no additional Serbian tax is due.
- If it is lower (e.g. 10% on US dividends under the Serbia–US treaty), you pay the difference in Serbia.
- Withholding is matched to the payment it belongs to: a dividend's WHT to that dividend, and WHT on credit interest to that month's interest.
- A withholding reversal (a positive WHT row, e.g. when IBKR re-books WHT at a corrected rate) reduces the credit. If more is reversed than was withheld, the payment is reported as an error instead of being filed.

**Example:**

| Item | Amount |
|---|---|
| Gross dividend | $100 USD |
| NBS rate (USD→RSD) | 108.50 |
| Gross income | 10,850 RSD |
| Serbian tax (15%) | 1,627.50 RSD |
| Foreign WHT (10%) | 1,085 RSD |
| **Serbian tax due** | **542.50 RSD** |

---

## Exchange Rates

All amounts are reported in **RSD**. Rentier uses the **NBS middle rate** for the income date.

- If NBS formed no list on that day (weekend, holiday or any other day), the rate from the nearest earlier day on which it did is used; Rentier asks NBS about each earlier day rather than assuming which days have a list.
- That earlier rate is never used for a date that can still get its own: an income date in the future reports an error (manual entries with a future date are refused), and income dated today waits for NBS to publish today's list — the statement is retried on the next sync, and a manual entry asks you to try again later.
- Rates are cached in the local SQLite database for efficiency. A rate that is not a valid positive number is never used or stored.
- IBKR's own rates (`Base Currency Exchange Rate`) are used only for currencies NBS doesn't publish at all: the statement's rate to your account's base currency × the NBS rate of that base currency, both taken on the same date — the date of the NBS rate that applies to the income date. Such filings are marked as using a cross-rate. If the statement has no IBKR rate for that date (statements often list rates only for the period end), Rentier never borrows a rate from another date: the filing reports an error and must be filed manually. A currency NBS does publish never falls back to an IBKR rate — not even when no NBS rate is found within the look-back period; that filing reports an error instead.
- If NBS **cannot be reached** (network or service outage), or its exchange-rate list for that day cannot be read correctly, Rentier never substitutes an earlier day's rate or an IBKR rate — the NBS rate for that day may well exist. Instead nothing from that statement is saved, and the statement is retried automatically on the next sync. After 3 failed attempts it is marked as **Error**, with the reason shown, so it can be looked at.

---

## Filing Deadline

PP-OPO must be filed within **30 days** of the income date. If the deadline falls on a non-business day or a holiday, it shifts to the next business day.

**Example:**

| Income date | Deadline (+30) | Adjusted deadline |
|---|---|---|
| 2024-03-01 | 2024-03-31 (Sunday) | 2024-04-01 (Monday) |
| 2024-04-15 | 2024-05-15 (Wednesday) | 2024-05-15 |
| 2024-01-16 | 2024-02-15 (Thursday, holiday) | 2024-02-19 (Monday; 16 February is a holiday, then the weekend) |

---

## Serbian Public Holidays

Rentier imports the official list of Serbian public holidays for each year from the web ([timeanddate.com](https://www.timeanddate.com/holidays/serbia/)). The list includes the moving Orthodox Easter holidays (Good Friday to Easter Monday) and the days off that replace a holiday falling on a Sunday (for example, Tuesday 4 May 2027, when Labour Day overlaps Easter).

- At startup, Rentier imports the current and the next year. If you are offline, it tries again at the next start.
- When a filing needs a year that is not imported yet (for example, last year's dividends), Rentier imports that year first. This covers the year of the income date, the year of the deadline, and the year the exchange-rate look-back reaches.
- If a needed year cannot be imported, Rentier **does not calculate the filing**, because a missing holiday could move the deadline or change the exchange rate. A statement is retried at every sync until the holidays can be imported; this does not count toward the 3 failed attempts after which a statement is marked as **Error**. A manual entry shows an error. Check your internet connection and try again.
- A year is imported only if its whole holiday list could be read. If the website changes and part of the list cannot be read, nothing from that year is imported, rather than a list with a holiday missing.
- You can review the list, and add or edit days, under **Settings → Holidays**. An import never changes a day you added or edited yourself.

Standard holidays:

| Date | Holiday |
|---|---|
| January 1–2 | New Year |
| January 7 | Orthodox Christmas |
| February 15–16 | Statehood Day |
| Good Friday – Easter Monday | Orthodox Easter (date changes every year) |
| May 1–2 | Labour Day |
| November 11 | Armistice Day |

> If New Year, Statehood Day, Labour Day or Armistice Day falls on a Sunday, the next working day is also a day off.

---

## Filing Lifecycle

Each income event goes through the following stages:

```
Init → Filed → Paid
```

| Status | Meaning |
|---|---|
| **Init** | Rentier has calculated the filing; the XML is ready for export |
| **Filed** | The XML has been submitted to the ePorezi portal |
| **Paid** | The tax has been paid |

---

## PP-OPO Submission

Rentier generates an XML file that conforms to the schema published by the Serbian Tax Administration (`http://pid.purs.gov.rs`). To submit:

1. Export the XML (**Export PP-OPO XML**).
2. Log in to [ePorezi](https://www.purs.gov.rs/e-porezi.html).
3. Select **PP-OPO → Nova prijava** (New filing).
4. Upload the XML.
5. Confirm and submit.

Each income event requires its own separate submission.

---

## Frequently Asked Questions

**Do I have to file PP-OPO if the foreign WHT is already ≥ 15%?**
Yes, filing is mandatory even for informational purposes.

**What if I received dividends in multiple currencies?**
Each one is converted independently at the NBS rate.

**What if NBS doesn't have a rate for a currency?**
If NBS doesn't publish the currency at all, a cross-rate is built from the statement's IBKR rate (see Exchange Rates). If that's not available either (or the statement has an IBKR rate only for other dates), or the currency is one NBS publishes but no rate was found — the filing reports an error and must be entered manually.

**Is there a Serbia–US tax treaty?**
Yes, the rate is typically 10% (instead of 30%), which is credited in Serbia.

**What if I miss a filing deadline?**
Rentier does not block late filing; penalties are determined by the Tax Administration.

**What if my broker corrects a dividend or interest payment?**
Rentier detects the correction and flags it in the log; the filing must be adjusted manually. A changed amount **or changed withholding tax** for the same payment is flagged as a correction. Duplicates are ignored. Manual entries follow the same rule: adding a filing for the same income type, paying entity, date and currency as an existing one (in any letter case) is refused — edit or delete the existing filing instead. An entry that differs only in withholding is refused as a correction, not as a duplicate.

Within one statement, a reversal and a re-booked payment on the same date are netted. A payment that nets to zero (fully reversed) creates no filing. This applies to dividends and to credit interest: a negative credit interest row lowers that month's taxable interest. A reversal on its own (net negative, e.g. a reversal of a dividend or interest paid in an earlier statement) is reported as an error: correct the original filing manually.

**I receive income in two currencies on the same day — is that one filing or two?**
Two. IBKR credits interest separately per currency (e.g. USD and EUR on the same month-end date), and each currency is its own income event with its own filing. Filings created before Rentier recorded the currency (versions before this change) still count as a match in any currency: if a second-currency payment from that period was flagged as a correction, delete the old filing and re-import the statement.

**What if a row in my statement can't be read?**
The rest of the statement is still processed, but the statement is marked **Partial Error** (or **Error** if nothing could be filed) and the unreadable row is listed in the sync log, so no income is silently left out of your filings.

---

## Further Reading

- [Serbian Tax Administration — PP-OPO form](https://www.purs.gov.rs) (search for "PP-OPO")
- [ePorezi portal](https://www.purs.gov.rs/e-porezi.html)
- [NBS exchange rates](https://www.nbs.rs/kurs-liste/kursna-lista)
- [Serbia–US Double Taxation Treaty](https://www.mfin.gov.rs) — search bilateral treaties

---

## See Also

- [Getting Started](GETTING-STARTED.md) — set up Rentier and run your first import
- [IBKR Activity Statement Setup](IBKR-SETUP.md) — generate the right CSV from Interactive Brokers
