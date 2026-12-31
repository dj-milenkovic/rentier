using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Rentier.Infrastructure.ExchangeRates;

internal enum NbsRatePageKind
{
    NotAnswer,
    Refused,
    List,
}

/// <summary>
/// One row of the NBS list; <see cref="RateToRsd"/> is null when the unit or middle cell is unreadable, or
/// when a supported currency's row does not carry its ISO 4217 numeric code in the second column.
/// </summary>
internal readonly record struct NbsRateRow(string Code, decimal? RateToRsd);

/// <summary>
/// <see cref="Problem"/> is a fixed reason token safe to log, set only for <see cref="NbsRatePageKind.NotAnswer"/>.
/// <see cref="FormationDate"/> and <see cref="Rows"/> are set only for <see cref="NbsRatePageKind.List"/>.
/// </summary>
internal sealed record NbsRatePageResult(
    NbsRatePageKind Kind, DateOnly? FormationDate, IReadOnlyList<NbsRateRow> Rows, string? Problem)
{
    internal static NbsRatePageResult NotAnswer(string problem) => new(NbsRatePageKind.NotAnswer, null, [], problem);
}

/// <summary>
/// Reads the NBS web-app results page for list type 3 (official middle rate). Identity, structure and
/// numbers are checked by element ids, attribute values and fixed formats only, never by heading text,
/// so the page language cannot change the outcome.
/// </summary>
internal static partial class NbsRatePage
{
    private const string PageDateFormat = "d.M.yyyy.";
    private const string MiddleRateListType = "3";
    private const int RateRowCellCount = 5;
    private const int NumericCodeCell = 1;
    private const int UnitCell = 3;
    private const int MiddleCell = 4;

    private static readonly NumberFormatInfo CommaDecimal = new()
    {
        NumberDecimalSeparator = ",",
        NegativeSign = "-",
        PositiveSign = "+",
    };

    private static readonly Dictionary<string, int> IsoNumericCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AED"] = 784,
        ["AUD"] = 36,
        ["CAD"] = 124,
        ["CHF"] = 756,
        ["CZK"] = 203,
        ["DKK"] = 208,
        ["EUR"] = 978,
        ["GBP"] = 826,
        ["HUF"] = 348,
        ["JPY"] = 392,
        ["NOK"] = 578,
        ["PLN"] = 985,
        ["SEK"] = 752,
        ["TRY"] = 949,
        ["USD"] = 840,
    };

    internal static NbsRatePageResult Parse(IDocument document, DateOnly requested)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!IsResultsPageFor(document, requested))
            return NbsRatePageResult.NotAnswer("not-results-page");

        var tables = document.QuerySelectorAll("table");
        if (tables.Length == 0)
            return new NbsRatePageResult(NbsRatePageKind.Refused, null, [], null);
        if (tables.Length > 1)
            return NbsRatePageResult.NotAnswer("table-count");

        var formationDate = SingleFormationDate(document);
        if (formationDate is null)
            return NbsRatePageResult.NotAnswer("no-formation-date");
        if (formationDate > requested)
            return NbsRatePageResult.NotAnswer("formation-after-request");

        var rows = ReadRows(tables[0]);
        if (rows.Count == 0)
            return NbsRatePageResult.NotAnswer("no-rate-rows");

        return new NbsRatePageResult(NbsRatePageKind.List, formationDate, rows, null);
    }

    internal static bool TryParseUnit(string? text, out int unit)
    {
        unit = 0;
        return int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out unit)
               && unit > 0;
    }

    internal static bool TryParseMiddle(string? text, out decimal middle)
    {
        middle = 0m;
        var trimmed = text?.Trim();
        return trimmed is not null
               && MiddleSyntax().IsMatch(trimmed)
               && decimal.TryParse(
                   trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CommaDecimal, out middle)
               && middle > 0m;
    }

    private static bool IsResultsPageFor(IDocument document, DateOnly requested)
    {
        if (document.QuerySelector("form#searchParamForm") is null)
            return false;

        var echoed = document.QuerySelector("input#Date")?.GetAttribute("value")?.Trim();
        if (!DateOnly.TryParseExact(echoed, PageDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var echoedDate)
            || echoedDate != requested)
            return false;

        var selected = document.QuerySelectorAll("select#ExchangeRateListTypeID option[selected]");
        return selected.Length == 1 && selected[0].GetAttribute("value") == MiddleRateListType;
    }

    private static DateOnly? SingleFormationDate(IDocument document)
    {
        var dates = document.QuerySelectorAll("h6")
            .SelectMany(h => PageDate().Matches(h.TextContent).Select(m => m))
            .Select(m => DateOnly.TryParseExact(
                m.Value, PageDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? (DateOnly?)date
                : null)
            .Where(d => d is not null)
            .Distinct()
            .ToList();

        return dates.Count == 1 ? dates[0] : null;
    }

    private static List<NbsRateRow> ReadRows(IElement table)
    {
        var rows = new List<NbsRateRow>();
        foreach (var tr in table.QuerySelectorAll("tbody tr"))
        {
            var cells = tr.Children.Where(c => c.LocalName == "td").ToList();
            if (cells.Count != RateRowCellCount)
                continue;

            var code = cells[0].TextContent.Trim();
            if (!CurrencyCode().IsMatch(code))
                continue;

            var unitReadable = TryParseUnit(cells[UnitCell].TextContent, out var unit);
            var middleReadable = TryParseMiddle(cells[MiddleCell].TextContent, out var middle);
            var readable = unitReadable && middleReadable
                           && HasExpectedNumericCode(code, cells[NumericCodeCell].TextContent);
            rows.Add(new NbsRateRow(code.ToUpperInvariant(), readable ? middle / unit : null));
        }

        return rows;
    }

    private static bool HasExpectedNumericCode(string code, string text)
        => !IsoNumericCodes.TryGetValue(code, out var expected)
           || (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var actual)
               && actual == expected);

    [GeneratedRegex(@"(?<!\d)\d{1,2}\.\d{1,2}\.\d{4}\.")]
    private static partial Regex PageDate();

    [GeneratedRegex("^[+-]?[0-9]+(,[0-9]+)?$")]
    private static partial Regex MiddleSyntax();

    [GeneratedRegex("^[A-Za-z]{3}$")]
    private static partial Regex CurrencyCode();
}
