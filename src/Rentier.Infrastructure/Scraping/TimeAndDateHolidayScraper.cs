using System.Globalization;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Domain.Enums;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.Scraping;

internal sealed class TimeAndDateHolidayScraper : IHolidayImporter
{
    private readonly HttpClient _http;
    private readonly ILogger<TimeAndDateHolidayScraper> _logger;

    public TimeAndDateHolidayScraper(HttpClient http, ILogger<TimeAndDateHolidayScraper> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<Result<IReadOnlyList<HolidayEntryDto>, Error>> ImportAsync(
        int year, CancellationToken cancellationToken = default)
    {
        string html;
        try
        {
            var url = $"https://www.timeanddate.com/holidays/serbia/{year}?hol=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.AcceptLanguage.ParseAdd("en-US");
            using var response = await _http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            html = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        // TaskCanceledException is an HttpClient timeout unless the caller cancelled —
        // caller cancellation must propagate, not become HOLIDAY_IMPORT_FAILED.
        catch (Exception ex) when (
            ex is HttpRequestException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.HolidayRequestFailed(ex, year);
            return Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
                new Error("HOLIDAY_IMPORT_FAILED", $"Failed to fetch holidays: {ex.Message}"));
        }

        try
        {
            var config = Configuration.Default;
            var context = BrowsingContext.New(config);
            var document = await context.OpenAsync(req => req.Content(html), cancellationToken);

            var table = document.QuerySelector("#holidays-table");
            if (table == null)
            {
                _logger.HolidayTableMissing(year);
                return Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
                    new Error("HOLIDAY_PARSE_ERROR", "Could not find #holidays-table in the response"));
            }

            // All or nothing: a row that cannot be read may be a holiday that would then be missing
            // for the whole year (a missing Good Friday moves deadlines), so the year is not imported.
            var unreadableRow = TryParseHolidays(table, year, out var results);
            if (unreadableRow is { } rowNumber)
            {
                _logger.HolidayRowUnreadable(year, rowNumber);
                return Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
                    new Error("HOLIDAY_PARSE_ERROR",
                        $"Row {rowNumber} of the holiday list for {year} could not be read, so none of that " +
                        "year's holidays were imported. The website layout may have changed."));
            }

            if (results.Count == 0)
            {
                _logger.NoHolidaysFound(year);
                return Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
                    new Error("HOLIDAY_NOT_FOUND", $"No national holidays found for year {year}"));
            }

            _logger.HolidaysImported(results.Count, year);

            return Result<IReadOnlyList<HolidayEntryDto>, Error>.Success(results);
        }
        // Boundary translation: scraping third-party HTML can fail in ways that cannot be
        // enumerated, so everything except cancellation becomes HOLIDAY_PARSE_ERROR.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.HolidayParseFailed(ex, year);
            return Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
                new Error("HOLIDAY_PARSE_ERROR", $"Failed to parse holidays: {ex.Message}"));
        }
    }

    /// <summary>
    /// Reads every holiday row of the table and keeps the national holidays, the first occurrence
    /// of each date. A holiday row is a row with data cells (header and month-separator rows have
    /// none): it must have a date, a weekday that matches that date in <paramref name="year"/>
    /// (which also proves the page is for that year), a name and a type.
    /// </summary>
    /// <returns>Null when every row was read; otherwise the 1-based number of the first unreadable row.</returns>
    private static int? TryParseHolidays(IElement table, int year, out List<HolidayEntryDto> results)
    {
        results = [];
        var seenDates = new HashSet<DateOnly>();
        var rowNumber = 0;

        foreach (var row in table.QuerySelectorAll("tr"))
        {
            var cells = row.QuerySelectorAll("td");
            if (cells.Length == 0)
                continue;

            rowNumber++;
            var parsed = ParseHolidayRow(row, cells, year);
            if (parsed is null)
                return rowNumber;

            var (date, name, isNational) = parsed.Value;
            if (isNational && seenDates.Add(date))
                results.Add(new HolidayEntryDto(date, name, HolidaySource.Web));
        }

        return null;
    }

    private static (DateOnly Date, string Name, bool IsNational)? ParseHolidayRow(
        IElement row, IHtmlCollection<IElement> cells, int year)
    {
        if (cells.Length < 3)
            return null;

        var dateText = row.QuerySelector("th")?.TextContent.Trim();
        if (dateText is null || !TryParseHolidayDate(dateText, year, out var date))
            return null;

        if (!TryParseWeekday(cells[0].TextContent.Trim(), out var weekday) || weekday != date.DayOfWeek)
            return null;

        var name = (cells[1].QuerySelector("a")?.TextContent ?? cells[1].TextContent).Trim();
        var type = cells[2].TextContent.Trim();
        if (name.Length == 0 || type.Length == 0)
            return null;

        return (date, name, type.Contains("National Holiday", StringComparison.Ordinal));
    }

    /// <summary>Reads an English weekday name, full ("Friday") or abbreviated ("Fri").</summary>
    private static bool TryParseWeekday(string text, out DayOfWeek weekday)
    {
        var format = CultureInfo.InvariantCulture.DateTimeFormat;
        var index = Array.FindIndex(format.DayNames, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            index = Array.FindIndex(format.AbbreviatedDayNames, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        weekday = index < 0 ? default : (DayOfWeek)index;
        return index >= 0;
    }

    private static bool TryParseHolidayDate(string text, int year, out DateOnly date)
    {
        if (DateTime.TryParseExact(text, ["d MMM", "dd MMM"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)
            && (parsed.Month != 2 || parsed.Day != 29 || DateTime.IsLeapYear(year)))
        {
            date = new DateOnly(year, parsed.Month, parsed.Day);
            return true;
        }
        date = default;
        return false;
    }
}
