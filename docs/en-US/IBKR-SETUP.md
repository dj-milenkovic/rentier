# IBKR Activity Statement Setup

This guide explains how to generate the correct CSV export from Interactive Brokers (IBKR) and how to connect it to Rentier — either by uploading it manually or by letting Rentier fetch it automatically from your email inbox.

---

## What Rentier Needs

Rentier parses the **Activity Statement** CSV format exported from IBKR. It looks for these sections:

| Section name (in CSV) | What it contains | Required? |
|---|---|---|
| `Dividends` | Gross dividend payments per stock, date, and currency | Yes (if you have dividends) |
| `Withholding Tax` | Foreign tax already deducted from each dividend | Yes (if withholding was applied) |
| `Interest` | Credit interest (earned) and debit interest (charged) | Yes (if you have interest income) |
| `Base Currency Exchange Rate` | IBKR's own FX rates for the period | Recommended as fallback |
| `Account Information` | The IBKR account the statement belongs to | Only if you set **Expected IBKR accounts** on the importer |

> **Only these sections are read.** From `Account Information`, Rentier uses only the account id, to compare it with the accounts you expect; it never creates a filing. IBKR may hide the middle digits (`U***4567`). You can enter the full id or that form in **Expected IBKR accounts**; if digits are hidden in either one, Rentier compares only the letters and the visible last digits. The check is confirmed only for statements of a single account; in a consolidated statement, an extra account may go unnoticed. All other sections in the Activity Statement (trades, corporate actions, cash balances, etc.) are safely ignored.

---

## Option A — Manual Export (Simplest)

### Step 1 — Log in to IBKR Client Portal

Go to [https://www.ibkr.com/portal](https://www.ibkr.com/portal) and sign in.

### Step 2 — Navigate to Statements

In the menu, go to **Performance & Reports → Statements**.

### Step 3 — Generate an Activity Statement

1. Select **Statement type: Activity**.
2. Set the **date range** — typically a full calendar year (January 1 – December 31) to capture all income events.
3. Set **Format: CSV**.
4. Make sure the following sections are **included**:
   - Dividends
   - Withholding Tax
   - Interest
   - Base Currency Exchange Rate (recommended)
   - Account Information (only needed if you set **Expected IBKR accounts** on the importer)
5. Click **Run** or **Create Statement**.

> The download button appears once the statement is generated. IBKR may take up to a minute.

### Step 4 — Upload to Rentier

In Rentier, go to **Importers → [your importer] → Upload Statement**, select the CSV file, and click **Process**.

---

## Option B — Email Automation via a Custom Statement

IBKR can email you an Activity Statement every day or every month. Rentier monitors your inbox and imports the attachments automatically.

> **Do not use a Flex Query.** Flex Queries are a different report type with a different CSV layout. Rentier reads only the Activity Statement layout, in which every row starts with a section name, such as `Dividends,Data,...`.

### Step 1 — Create a Custom Statement in IBKR

1. In Client Portal, go to **Performance & Reports → Statements**.
2. In **Custom Statements**, click **+** to create a new one.
3. Give it a descriptive name, e.g. `Rentier Monthly`.
4. Under **Sections**, select at minimum:
   - **Dividends**
   - **Withholding Tax**
   - **Interest**
   - **Base Currency Exchange Rate**
   - **Account Information** (only needed if you set **Expected IBKR accounts** on the importer)
5. Set **Format: CSV** and save the statement.
6. Open the statement **delivery settings** and choose delivery **by email with the attachment** for this statement, daily or monthly.
7. Run the statement once, download it, and check that it matches [Understanding the CSV Format](#understanding-the-csv-format).

> Menu names in Client Portal can differ. When the first email arrives, check that it comes from an `@interactivebrokers.com` address and that the attachment is a `.csv` file. If the attachment is not a CSV file, check the format of the custom statement and its delivery settings.

### Step 2 — Configure a Mailbox in Rentier

See [Getting Started — Step 5](GETTING-STARTED.md#step-5--configure-email-automation-optional) for full mailbox setup instructions.

### Step 3 — Configure Importer Filters

Edit your Importer and set the following filter fields to match the emails IBKR sends:

| Filter field | Recommended value | Notes |
|---|---|---|
| From filter | `interactivebrokers.com` | The sender's domain or address, matched exactly; the email must also pass your provider's DKIM/DMARC check |
| Subject filter | `Activity Statement` | Substring match on subject; copy a fixed part of the subject from the email you received |
| Attachment regex | `.*\.csv` | Regex matched against attachment filename; **required when a mailbox is linked** |

> **The attachment regex is required.** Rentier won't save an importer with a mailbox and no attachment regex; one saved earlier reports "nothing imported" in the sync log.

### Step 4 — Run a Sync

In Rentier, go to **Sync → Run Now**. After the first successful sync, subsequent syncs only process emails newer than the last imported message.

---

## Understanding the CSV Format

If you want to verify that your file is correct before importing, open it in a text editor. Rentier looks for rows structured like this:

### Dividends
```
Dividends,Header,Currency,Date,Description,Amount,...
Dividends,Data,USD,2024-03-15,"AAPL(US0378331005) Cash Dividend",48.50,...
Dividends,Data,USD,2024-06-15,"AAPL(US0378331005) Cash Dividend",52.00,...
Dividends,Total,USD,...
```

### Withholding Tax
```
Withholding Tax,Header,Currency,Date,Description,Amount,...
Withholding Tax,Data,USD,2024-03-15,"AAPL(US0378331005) Cash Dividend",-7.28,...
```

> **Note:** Withholding tax amounts are **negative** in IBKR's CSV (they represent money deducted). Rentier handles this automatically. A **positive** withholding row is a reversal (refund) and reduces the withholding of the same payment.

> Amounts are read as IBKR writes them: an optional leading minus, a decimal point, and thousands separators in quoted cells (`"1,234.56"`). Parentheses for negatives, currency symbols and exponent notation are rejected as unreadable rows.

### Interest
```
Interest,Header,Currency,Date,Description,Amount,...
Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,12.45,...
Interest,Data,USD,2024-01-31,USD Debit Interest for Jan-2024,-3.20,...
```

> Rentier only processes rows whose description contains **"Credit Interest"** or **"Debit Interest"**. A row whose description contains neither phrase is reported as a row error (`INTEREST_TYPE_UNKNOWN`) and is not imported, so the statement ends **Partial Error** (or **Error** if nothing else in it could be filed). Check the row (for example interest from the stock-lending programme) and file it manually if it is taxable income. Total rows are ignored.
>
> Credit interest rows on the same date and currency are added up with their sign, so a negative "Credit Interest" row (an adjustment or reversal) lowers that month's taxable interest. Debit interest is always read as a positive amount.

### Base Currency Exchange Rate
```
Base Currency Exchange Rate,Header,FromCurrency,Date,...,ToCurrency,Rate,...
Base Currency Exchange Rate,Data,USD,2024-03-15,...,EUR,0.91723,...
```

---

## What Rentier Creates vs. Ignores

| Input | What Rentier creates |
|---|---|
| A `Dividends,Data` row | A potential filing with income type **Dividend** |
| A matched `Withholding Tax,Data` row | WHT credit applied to the corresponding dividend filing |
| An `Interest,Data` row with "Credit Interest" | A potential filing with income type **Interest** |
| An `Interest,Data` row with "Debit Interest" | Imported but not used for tax filings (debit interest is not taxable income in Serbia — verify with your advisor) |
| An `Interest,Data` row with any other description | Reported as a row error (`INTEREST_TYPE_UNKNOWN`); not imported — file it manually if it is taxable |
| Unmatched WHT row (no corresponding dividend) | Reported as a row error on the report; no filing created |
| Dividend or credit interest rows that net to zero (fully reversed) | No filing; noted in the log only |
| Dividend or credit interest rows that net negative (a reversal on its own) | Reported as a row error; correct the original filing manually |
| The account in `Account Information` | No filing; compared with the importer's **Expected IBKR accounts**, if set |
| Any other section | Ignored entirely |

---

## Troubleshooting

### "This file could not be read as an IBKR Activity Statement"
The file is damaged, or it contains none of the four income and exchange-rate sections (`Dividends`, `Withholding Tax`, `Interest`, `Base Currency Exchange Rate`). In the sync log the same problem reads "No recognised IBKR sections found in the CSV" or "The statement could not be read". This usually means:
- You exported the wrong statement type (e.g. Trade Confirmation instead of Activity Statement)
- The file is an XML export rather than CSV — re-export and choose **CSV format**

### "It names an IBKR account that is not among this importer's expected accounts, or one that Rentier cannot read"
The importer has **Expected IBKR accounts** set and the statement names a different account, an extra one, or one that Rentier cannot read. No filings were created. If the statement is not yours, delete the report.
- **The account is yours and only missing from the list:** add it in **Settings → Importers**, delete the report and import the file again (for a statement that arrived by email, run **Replay from Date**).
- **An account cannot be read:** the account row is blank or incomplete, or hides more than the middle digits. Adding an account does not help; delete the report and export the statement again.

### "It names no IBKR account that Rentier can read"
The importer has **Expected IBKR accounts** set, but the statement has no `Account Information` section, or the account in it cannot be read. A masked id such as `U***4567` is fine, but at least the last 4 digits must be visible. An account alias does not count. No filings were created. Export the statement again with that section, delete the report and import the new file. You can also clear the expected accounts in **Settings → Importers**, but that turns the check off for all later imports of this importer.

### "No income row in it could be processed"
The statement was saved with status **Error** and created no filings, because every income row in it failed. Check the file. If a row corrects income that already has a filing, do not enter it as an extra filing. If you have not submitted the existing filing yet, delete it and enter the correct amounts manually; if you have, correct it with the Tax Administration. Otherwise, enter the income manually if needed.

### "WHT_UNMATCHED — No dividend found for WHT entry"
The withholding tax row references a stock and date for which no dividend was found in the same file. Possible causes:
- The `Dividends` section was not included in the export — re-export with it enabled
- The date range is too narrow and misses the corresponding dividend

### "WHT_CURRENCY_MISMATCH"
The withholding tax was deducted in a different currency than the dividend. This is unusual but can happen with multi-currency accounts. Review the raw CSV and consult your tax advisor.

### "DIVIDEND_NET_NEGATIVE"
The dividend rows for one stock, date and currency add up to a negative amount — typically IBKR reversing a dividend that was paid in an earlier statement. No filing is created. Correct (or delete) the original filing manually.

### "INTEREST_NET_NEGATIVE"
The credit interest rows for one date and currency add up to a negative amount — typically IBKR reversing interest that was paid in an earlier statement. No filing is created. Correct (or delete) the original filing manually.

### "WHT_WITHOUT_INCOME"
The dividend or credit interest was fully reversed, but withholding tax remains on it. Check the statement: the withholding reversal may be in a later statement.

### "WHT_NET_REFUND"
More withholding tax was reversed than was withheld for one payment (e.g. a refund of withholding from an earlier statement). No filing is created; adjust the original filing manually.

### "INTEREST_TYPE_UNKNOWN"
An `Interest,Data` row whose description contains neither "Credit Interest" nor "Debit Interest" was not imported. The report ends Partial Error (or Error if nothing else could be filed). Check that row of the statement and, if it is taxable income, file it manually.

### "ROW_TOO_SHORT"
A row has fewer columns than expected. This is usually a damaged or hand-edited file; re-export the statement from IBKR.

### Empty import after email sync
Check the following in order:
1. The sync log has no "nothing imported" line for the importer (missing From filter or attachment regex)
2. The **From filter** and **Subject filter** match the actual emails IBKR sends. The From filter is the sender's domain (`interactivebrokers.com`), not part of the display name
3. The sync log has no "skipped" or "not imported" warnings. These mean the email failed the sender check (see [Getting Started — Email filter fields](GETTING-STARTED.md#email-filter-fields-optional--required-only-for-email-automation))
4. The mailbox credentials are correct (try connecting with a standard IMAP client first)
5. IBKR has actually sent a statement — check the email inbox directly

---

## Next Steps

- [Getting Started](GETTING-STARTED.md) — full setup walkthrough including mailbox and profile configuration
- [Serbian PP-OPO Tax Overview](TAX-OVERVIEW.md) — understand the tax rules Rentier applies
