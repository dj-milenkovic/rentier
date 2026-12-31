using System.Globalization;
using System.Text.RegularExpressions;
using CsvHelper;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.Parsing;

public sealed partial class IbkrCsvParser(ILogger<IbkrCsvParser> logger) : IStatementParser
{
    // Logging rule for this class: counts and error codes only. Statement content (amounts,
    // tickers, account ids) and CsvHelper messages, which quote the raw record, never go in a template.
    private readonly ILogger<IbkrCsvParser> _logger = logger;

    public async Task<Result<StatementParseResult, Error>> ParseAsync(
        Stream csvStream, CancellationToken cancellationToken = default)
    {
        try
        {
            var rows = new List<string[]>();
            try
            {
                await ReadRowsAsync(csvStream, rows, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.StatementUnreadable(ex);
                return Result<StatementParseResult, Error>.Failure(ParseException(rows.Count + 1));
            }

            var knownSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Dividends", "Withholding Tax", "Interest", "Base Currency Exchange Rate"
            };
            bool hasAnySection = rows.Any(r =>
                r.Length >= 1 && knownSections.Contains(r[0]));

            if (!hasAnySection)
            {
                _logger.StatementHasNoSections(rows.Count);
                return Result<StatementParseResult, Error>.Failure(
                    new Error("INVALID_FORMAT", "No recognised IBKR sections found in the CSV."));
            }

            var allErrors = new List<ParseError>();

            var (dividends, dividendRows, divErrors) = ParseDividends(rows);
            allErrors.AddRange(divErrors);

            var (interest, interestRows, intErrors) = ParseInterest(rows);
            allErrors.AddRange(intErrors);

            allErrors.AddRange(PairWithholdingTax(rows, dividends, interest));

            allErrors.AddRange(RejectInvalidNetAmounts(dividends, dividendRows, interest, interestRows));

            var (fxRates, fxErrors) = ParseExchangeRates(rows);
            allErrors.AddRange(fxErrors.Select(e => e with { Severity = ParseSeverity.Warning }));

            var (accountIds, unreadableAccountRows) = ParseAccounts(rows);

            _logger.StatementParsed(
                dividends.Count, interest.Count, fxRates.Count, allErrors.Count, accountIds.Count);

            return Result<StatementParseResult, Error>.Success(new StatementParseResult(
                dividends.Values.ToList().AsReadOnly(),
                interest.Values.ToList().AsReadOnly(),
                fxRates,
                allErrors.AsReadOnly(),
                accountIds,
                unreadableAccountRows));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.StatementParseFailed(ex);
            return Result<StatementParseResult, Error>.Failure(ParseException(null));
        }
    }

    private static Error ParseException(int? rowNumber) => new(PARSE_EXCEPTION, rowNumber is { } row
        ? string.Create(CultureInfo.InvariantCulture, $"The statement could not be read at row {row}")
        : "The statement could not be read");

    // CsvHelper 34 auto-detects the separator and expects a header row by default, and IBKR
    // statements are ragged (every section has a different column count). Pin everything the
    // parser depends on so a library default can never silently reshape the statement.
    private static readonly CsvReaderOptions ReaderOptions = new()
    {
        Separator = ',',
        HasHeader = false,
        SkipEmptyLines = true,
        TrimWhitespace = false,
        FieldCountMismatch = CsvFieldCountHandling.Allow,
        MissingField = CsvMissingFieldHandling.ReturnEmpty,
        MalformedData = CsvMalformedDataHandling.Recover,
        FormatProvider = CultureInfo.InvariantCulture,
    };

    private static async Task ReadRowsAsync(
        Stream stream, List<string[]> rows, CancellationToken ct)
    {
        await using var csv = CsvReader.Create(stream, ReaderOptions, leaveOpen: true);

        while (await csv.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            var record = new string[csv.FieldCount];
            for (var i = 0; i < record.Length; i++)
                record[i] = csv.GetString(i);
            rows.Add(record);
        }
    }

    private const string PARSE_EXCEPTION = "PARSE_EXCEPTION";
    private const string ROW_AMOUNT_INVALID = "ROW_AMOUNT_INVALID";
    private const string INTEREST_TYPE_UNKNOWN = "INTEREST_TYPE_UNKNOWN";
    private const string INTEREST_TYPE_UNKNOWN_MESSAGE =
        "Interest row is neither credit nor debit interest; its amount was not imported. If it is taxable income, file it manually.";
    private const string ACCOUNT_SEPARATORS = ",;:()/&-";
    private const string LETTER_MASK = "XXX";
    private const int ISIN_MATCH_TIMEOUT_MS = 250;

    // ISIN pattern: (XX0000000000) — 2 letter country + 9 alphanumeric + 1 digit.
    // IBKR descriptions look like "AAPL(US0378331005) Cash Dividend" — the ISIN is mid-string,
    // so we strip the ISIN parenthetical and everything after it to recover the entity name.
    // Timeout: the input is statement text from the user's file; a timeout surfaces as a parse
    // failure (PARSE_EXCEPTION) through the existing catch instead of stalling the import.
    [GeneratedRegex(@"\s*\([A-Z]{2}[A-Z0-9]{9}\d\).*$", RegexOptions.None, ISIN_MATCH_TIMEOUT_MS)]
    private static partial Regex IsinPattern();

    /// <summary>
    /// Strips the ISIN parenthetical (e.g. "(US0378331005)") and any trailing suffix from a
    /// description, returning just the entity name (e.g. "AAPL" from "AAPL(US0378331005) Cash Dividend").
    /// </summary>
    private static string StripIsin(string description) =>
        IsinPattern().Replace(description, string.Empty).Trim();

    /// <summary>
    /// Reads the "Dividends" section, summing signed amounts per (entity, date, currency): a
    /// reversal row (negative amount) nets against the original. The net is validated later, in
    /// <see cref="RejectInvalidNetAmounts"/>, once withholding is paired.
    /// </summary>
    private static (Dictionary<(string Entity, DateOnly Date, string Currency), DividendRecord> dividends,
                    Dictionary<(string Entity, DateOnly Date, string Currency), int> firstRows,
                    List<ParseError> errors)
        ParseDividends(List<string[]> rows)
    {
        var dict = new Dictionary<(string, DateOnly, string), DividendRecord>();
        var firstRows = new Dictionary<(string, DateOnly, string), int>();
        var errors = new List<ParseError>();
        int rowIndex = 0;

        foreach (var record in rows)
        {
            rowIndex++;
            if (!TryReadDataRow(record, "Dividends", "Dividends", rowIndex, errors, out var currency, out var description)) continue;

            if (!TryParseDate(record[3].Trim(), rowIndex, "", errors, out var date)) continue;
            if (!TryParseDecimal(record[5].Trim(), rowIndex, ROW_AMOUNT_INVALID, "amount", errors, out var amount)) continue;

            var entity = StripIsin(description);
            var key = (entity, date, currency);

            AddToEvent(dict, firstRows, key, rowIndex,
                () => new DividendRecord(date, currency, entity, amount),
                existing => existing with { Amount = existing.Amount + amount });
        }

        return (dict, firstRows, errors);
    }

    /// <summary>
    /// Reads the "Withholding Tax" section and adds each row's amount onto the income event it
    /// belongs to: a dividend on (entity, date, currency), or — for rows describing withholding on
    /// credit interest — the credit interest on (currency, date). A row that matches no income event
    /// is returned as an Error diagnostic.
    /// IBKR books withholding as a negative amount and a withholding reversal (refund) as a positive
    /// one, so each row adds <c>-amount</c> to the event's withholding: a reversal reduces it.
    /// </summary>
    private static List<ParseError> PairWithholdingTax(
        List<string[]> rows,
        Dictionary<(string Entity, DateOnly Date, string Currency), DividendRecord> dividends,
        Dictionary<(string Currency, DateOnly Date, InterestType Type), InterestRecord> interest)
    {
        var errors = new List<ParseError>();
        int rowIndex = 0;

        foreach (var record in rows)
        {
            rowIndex++;
            if (!TryReadDataRow(record, "Withholding Tax", "WHT", rowIndex, errors, out var currency, out var description)) continue;
            var amountStr = record[5].Trim();

            if (!TryParseDate(record[3].Trim(), rowIndex, "WHT ", errors, out var date)) continue;
            if (!TryParseDecimal(amountStr, rowIndex, ROW_AMOUNT_INVALID, "WHT amount", errors, out var rawAmount)) continue;

            var withheld = -rawAmount;
            if (IsInterestWithholding(description))
                PairInterestWithholding((currency, date, InterestType.Credit), withheld, rowIndex, interest, errors);
            else
                PairDividendWithholding((StripIsin(description), date, currency), withheld, rowIndex, dividends, errors);
        }

        return errors;
    }

    /// <summary>IBKR describes withholding on interest as e.g. "Withholding @ 20% on Credit Interest for Jan-2024".</summary>
    private static bool IsInterestWithholding(string description)
        => description.Contains("Credit Interest", StringComparison.OrdinalIgnoreCase);

    private static (Dictionary<(string Currency, DateOnly Date, InterestType Type), InterestRecord> interest,
                    Dictionary<(string Currency, DateOnly Date, InterestType Type), int> firstRows,
                    List<ParseError> errors)
        ParseInterest(List<string[]> rows)
    {
        var dict = new Dictionary<(string, DateOnly, InterestType), InterestRecord>();
        var firstRows = new Dictionary<(string, DateOnly, InterestType), int>();
        var errors = new List<ParseError>();
        int rowIndex = 0;

        foreach (var record in rows)
        {
            rowIndex++;
            if (!TryReadInterestRow(record, rowIndex, errors, out var currency, out var description)) continue;

            if (!TryClassifyInterestType(description, out var type))
            {
                errors.Add(new ParseError(INTEREST_TYPE_UNKNOWN, INTEREST_TYPE_UNKNOWN_MESSAGE, rowIndex));
                continue;
            }

            if (!TryParseDate(record[3].Trim(), rowIndex, "interest ", errors, out var date)) continue;
            if (!TryParseDecimal(record[5].Trim(), rowIndex, ROW_AMOUNT_INVALID, "interest amount", errors, out var rawAmount)) continue;

            var amount = type == InterestType.Credit ? rawAmount : Math.Abs(rawAmount);
            var key = (currency, date, type);

            AddToEvent(dict, firstRows, key, rowIndex,
                () => new InterestRecord(date, currency, "Interactive Brokers", amount, type),
                existing => existing with { Amount = existing.Amount + amount });
        }

        return (dict, firstRows, errors);
    }

    /// <summary>
    /// Adds one statement row to its income event: the first row for <paramref name="key"/>
    /// creates the event and records its row number (where net-amount diagnostics point); later
    /// rows are summed into it.
    /// </summary>
    private static void AddToEvent<TKey, TRecord>(
        Dictionary<TKey, TRecord> events, Dictionary<TKey, int> firstRows, TKey key, int rowIndex,
        Func<TRecord> create, Func<TRecord, TRecord> add)
        where TKey : notnull
    {
        if (events.TryGetValue(key, out var existing))
        {
            events[key] = add(existing);
            return;
        }

        events[key] = create();
        firstRows[key] = rowIndex;
    }

    /// <summary>
    /// Removes income events whose net amounts cannot be filed and reports each one, at the row
    /// of its first statement line:
    /// <list type="bullet">
    /// <item>a dividend or credit interest that nets negative (a reversal of income booked in an
    /// earlier statement) — Error <c>DIVIDEND_NET_NEGATIVE</c> / <c>INTEREST_NET_NEGATIVE</c>; the
    /// earlier filing needs a manual correction;</item>
    /// <item>one that nets to zero (fully reversed) — Warning <c>DIVIDEND_NET_ZERO</c> /
    /// <c>INTEREST_NET_ZERO</c>, no filing; but Error <c>WHT_WITHOUT_INCOME</c> when withholding
    /// remains on it;</item>
    /// <item>an event whose withholding nets negative (more refunded than withheld) — Error
    /// <c>WHT_NET_REFUND</c>.</item>
    /// </list>
    /// </summary>
    private static List<ParseError> RejectInvalidNetAmounts(
        Dictionary<(string Entity, DateOnly Date, string Currency), DividendRecord> dividends,
        Dictionary<(string Entity, DateOnly Date, string Currency), int> dividendRows,
        Dictionary<(string Currency, DateOnly Date, InterestType Type), InterestRecord> interest,
        Dictionary<(string Currency, DateOnly Date, InterestType Type), int> interestRows)
    {
        var errors = new List<ParseError>();

        foreach (var (key, dividend) in dividends.ToList())
        {
            var error = NetAmountError(NetKind.Dividend, dividend.EntityName, dividend.Date, dividend.Currency,
                dividend.Amount, dividend.Withholding);
            if (error is null) continue;

            errors.Add(error with { RowNumber = dividendRows[key] });
            dividends.Remove(key);
        }

        foreach (var (key, credit) in interest.Where(i => i.Key.Type == InterestType.Credit).ToList())
        {
            var error = NetAmountError(NetKind.CreditInterest, credit.EntityName, credit.Date, credit.Currency,
                credit.Amount, credit.Withholding);
            if (error is null) continue;

            errors.Add(error with { RowNumber = interestRows[key] });
            interest.Remove(key);
        }

        return errors;
    }

    private enum NetKind { Dividend, CreditInterest }

    private static ParseError? NetAmountError(
        NetKind kind, string entity, DateOnly date, string currency, decimal amount, decimal withholding)
    {
        var (label, codePrefix, what) = kind == NetKind.Dividend
            ? ("Dividend", "DIVIDEND", "a dividend")
            : ("Credit interest", "INTEREST", "credit interest");

        if (amount < 0)
            return new ParseError($"{codePrefix}_NET_NEGATIVE",
                string.Create(CultureInfo.InvariantCulture,
                    $"{label} rows for '{entity}' on {date:yyyy-MM-dd} ({currency}) net to {amount}: " +
                    $"a reversal of {what} from an earlier statement. Correct the original filing manually."));

        if (withholding < 0)
            return WhtNetRefund(entity, date, currency, rowNumber: null);

        if (amount == 0 && withholding > 0)
            return new ParseError("WHT_WITHOUT_INCOME",
                string.Create(CultureInfo.InvariantCulture,
                    $"{label} rows for '{entity}' on {date:yyyy-MM-dd} ({currency}) net to zero, " +
                    $"but {withholding} withholding remains on them."));

        if (amount == 0)
            return new ParseError($"{codePrefix}_NET_ZERO",
                string.Create(CultureInfo.InvariantCulture,
                    $"{label} rows for '{entity}' on {date:yyyy-MM-dd} ({currency}) net to zero (fully reversed); no filing is needed."),
                Severity: ParseSeverity.Warning);

        return null;
    }

    private static ParseError WhtNetRefund(string entity, DateOnly date, string currency, int? rowNumber)
        => new("WHT_NET_REFUND",
            string.Create(CultureInfo.InvariantCulture,
                $"Withholding for '{entity}' on {date:yyyy-MM-dd} ({currency}) nets to a refund: " +
                $"more was reversed than withheld. Correct the original filing manually."), rowNumber);

    /// <summary>
    /// Classifies an Interest section row description as Credit or Debit interest.
    /// Returns false for non-standard rows, which callers report as <c>INTEREST_TYPE_UNKNOWN</c>.
    /// </summary>
    private static bool TryClassifyInterestType(string description, out InterestType type)
    {
        if (description.Contains("Credit Interest", StringComparison.OrdinalIgnoreCase))
        {
            type = InterestType.Credit;
            return true;
        }

        if (description.Contains("Debit Interest", StringComparison.OrdinalIgnoreCase))
        {
            type = InterestType.Debit;
            return true;
        }

        type = default;
        return false;
    }

    private static (IReadOnlyList<IbkrExchangeRate> rates, List<ParseError> errors)
        ParseExchangeRates(List<string[]> rows)
    {
        var dict = new Dictionary<(DateOnly Date, string From, string To), IbkrExchangeRate>();
        var errors = new List<ParseError>();
        int rowIndex = 0;

        foreach (var record in rows)
        {
            rowIndex++;
            if (!IsDataRow(record, "Base Currency Exchange Rate")) continue;
            if (record.Length < 7)
                continue;

            var fromCurrency = record[2].Trim();
            var toCurrency = record[5].Trim();
            var rateStr = record[6].Trim();

            if (!TryParseDate(record[3].Trim(), rowIndex, "FX rate ", errors, out var date)) continue;
            if (!TryParseDecimal(rateStr, rowIndex, ROW_AMOUNT_INVALID, "FX rate", errors, out var rate)) continue;
            if (rate <= 0)
            {
                errors.Add(new ParseError("RATE_NON_POSITIVE", $"FX rate must be positive, got '{rateStr}'.", rowIndex));
                continue;
            }

            var key = (date, fromCurrency, toCurrency);
            if (dict.ContainsKey(key))
                errors.Add(new ParseError("RATE_DUPLICATE",
                    string.Create(CultureInfo.InvariantCulture, $"Duplicate FX rate for {fromCurrency}/{toCurrency} on {date:yyyy-MM-dd}. Last value wins."), rowIndex));

            dict[key] = new IbkrExchangeRate(date, fromCurrency, toCurrency, rate);
        }

        return (dict.Values.ToList().AsReadOnly(), errors);
    }

    /// <summary>
    /// Reads the account ids named by the "Account…" rows of the "Account Information" section
    /// (metadata, not income), and the 1-based rows that list accounts of which one cannot be read.
    /// </summary>
    private static (IReadOnlyList<string> Ids, IReadOnlyList<int> UnreadableRows) ParseAccounts(List<string[]> rows)
    {
        var ids = new List<string>();
        var unreadableRows = new List<int>();
        foreach (var (index, record) in rows.Index().Where(row => IsAccountRow(row.Item)))
        {
            var (rowIds, hasUnreadable) = ReadAccountText(AccountText(record));
            ids.AddRange(rowIds);
            if (hasUnreadable && ListsAccounts(record))
                unreadableRows.Add(index + 1);
        }

        return (ids.Distinct().ToList().AsReadOnly(), unreadableRows.AsReadOnly());
    }

    private static bool IsAccountRow(string[] record)
        => record.Length >= 4
           && IsCell(record[0], "Account Information")
           && IsCell(record[1], "Data")
           && record[2].Trim().StartsWith("Account", StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(AccountText(record));

    /// <summary>
    /// Whether the row's value must be account ids. Other "Account…" fields, such as the type or the
    /// alias, may hold any text.
    /// </summary>
    private static bool ListsAccounts(string[] record)
        => IsCell(record[2], "Account") || IsCell(record[2], "Accounts Included");

    private static bool IsCell(string cell, string text)
        => cell.Trim().Equals(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value cell and every cell after it: an unquoted list of accounts spills over them.</summary>
    private static string AccountText(string[] record) => string.Join(' ', record.Skip(3));

    /// <summary>
    /// Reads the non-blank text of one account row. It is unreadable when it holds no account id, or
    /// when a word is neither an id nor a plain description.
    /// </summary>
    private static (List<string> Ids, bool HasUnreadable) ReadAccountText(string text)
    {
        var ids = new List<string>();
        var hasUnreadableWord = false;
        foreach (var word in AccountWords(text))
        {
            if (BrokerAccountId.TryParse(word, out var id))
                ids.Add(id.Value);
            else
                hasUnreadableWord |= !IsDescription(word);
        }

        return (ids, hasUnreadableWord || ids.Count == 0);
    }

    /// <summary>
    /// Splits only at white space and common ASCII separators, so that any other character, such as a
    /// bullet, stays in its word and makes it unreadable.
    /// </summary>
    private static string[] AccountWords(string text)
        => string.Concat(text.Select(c => char.IsWhiteSpace(c) || ACCOUNT_SEPARATORS.Contains(c) ? ' ' : c))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Whether the word can only be text beside an account id. A bare account prefix is not: it is what
    /// remains of an id hidden with separators, such as <c>U-------</c>.
    /// </summary>
    private static bool IsDescription(string word)
        => word.All(char.IsAsciiLetter)
           && !word.Contains(LETTER_MASK, StringComparison.OrdinalIgnoreCase)
           && !BrokerAccountId.IsPrefix(word);

    private static bool TryReadDataRow(
        string[] record, string sectionName, string tooShortPrefix,
        int rowIndex, List<ParseError> errors,
        out string currency, out string description)
    {
        currency = description = string.Empty;
        if (!IsDataRow(record, sectionName)) return false;
        if (record.Length < 6)
        {
            errors.Add(RowTooShort(tooShortPrefix, record.Length, rowIndex));
            return false;
        }
        if (IsTotalRow(record)) return false;
        currency = record[2].Trim();
        description = record[4].Trim();
        return true;
    }

    private static bool TryReadInterestRow(
        string[] record, int rowIndex, List<ParseError> errors,
        out string currency, out string description)
    {
        currency = description = string.Empty;
        if (!IsDataRow(record, "Interest")) return false;
        if (IsTotalRow(record)) return false;
        if (record.Length < 6)
        {
            errors.Add(RowTooShort("Interest", record.Length, rowIndex));
            return false;
        }
        currency = record[2].Trim();
        description = record[4].Trim();
        return true;
    }

    private static ParseError RowTooShort(string prefix, int fieldCount, int rowIndex)
        => new("ROW_TOO_SHORT", $"{prefix} row has {fieldCount} fields, expected >=6.", rowIndex);

    private static bool IsDataRow(string[] record, string sectionName)
        => record.Length >= 2
           && record[0].Equals(sectionName, StringComparison.OrdinalIgnoreCase)
           && record[1].Equals("Data", StringComparison.OrdinalIgnoreCase);

    private static bool IsTotalRow(string[] record)
        => record.Length >= 3
           && record[2].Trim().StartsWith("Total", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseDate(
        string raw, int rowIndex, string contextLabel,
        List<ParseError> errors, out DateOnly date)
    {
        if (DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
            return true;
        errors.Add(new ParseError("ROW_DATE_INVALID",
            $"Cannot parse {contextLabel}date '{raw}'.", rowIndex));
        return false;
    }

    /// <summary>
    /// What IBKR writes: an optional leading minus, a decimal point and, in quoted cells, thousands
    /// separators ("1,234.56"). Accounting parentheses, currency symbols, exponents and trailing
    /// signs are rejected — they are not IBKR output, and accepting them could misread a sign.
    /// </summary>
    private const NumberStyles AMOUNT_STYLE =
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands;

    private static bool TryParseDecimal(
        string raw, int rowIndex, string errorCode, string valueLabel,
        List<ParseError> errors, out decimal value)
    {
        if (decimal.TryParse(raw, AMOUNT_STYLE, CultureInfo.InvariantCulture, out value))
            return true;
        errors.Add(new ParseError(errorCode,
            $"Cannot parse {valueLabel} '{raw}'.", rowIndex));
        return false;
    }

    private static void PairInterestWithholding(
        (string Currency, DateOnly Date, InterestType Type) key, decimal withheld, int rowIndex,
        Dictionary<(string Currency, DateOnly Date, InterestType Type), InterestRecord> interest,
        List<ParseError> errors)
    {
        if (interest.TryGetValue(key, out var credit))
        {
            interest[key] = credit with { Withholding = credit.Withholding + withheld };
            return;
        }

        errors.Add(new ParseError("WHT_UNMATCHED",
            string.Create(CultureInfo.InvariantCulture, $"No credit interest found for interest WHT entry: date={key.Date:yyyy-MM-dd}, currency='{key.Currency}'."), rowIndex));
    }

    private static void PairDividendWithholding(
        (string Entity, DateOnly Date, string Currency) key, decimal withheld, int rowIndex,
        Dictionary<(string Entity, DateOnly Date, string Currency), DividendRecord> dividends,
        List<ParseError> errors)
    {
        if (dividends.TryGetValue(key, out var dividend))
        {
            dividends[key] = dividend with { Withholding = dividend.Withholding + withheld };
        }
        else
        {
            bool sameDateEntity = dividends.Keys.Any(k => k.Entity == key.Entity && k.Date == key.Date);
            if (sameDateEntity)
                errors.Add(new ParseError("WHT_CURRENCY_MISMATCH",
                    string.Create(CultureInfo.InvariantCulture, $"WHT currency '{key.Currency}' does not match dividend currency for '{key.Entity}' on {key.Date:yyyy-MM-dd}."), rowIndex));
            else
                errors.Add(new ParseError("WHT_UNMATCHED",
                    string.Create(CultureInfo.InvariantCulture, $"No dividend found for WHT entry: entity='{key.Entity}', date={key.Date:yyyy-MM-dd}, currency='{key.Currency}'."), rowIndex));
        }
    }
}
