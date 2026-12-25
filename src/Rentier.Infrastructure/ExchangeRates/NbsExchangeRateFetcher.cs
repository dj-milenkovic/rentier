using System.Globalization;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.ExchangeRates;

public sealed class NbsExchangeRateFetcher : IExchangeRateFetcher
{
    private readonly HttpClient _http;
    private readonly IExchangeRateCacheRepository _cache;
    private readonly ILogger<NbsExchangeRateFetcher> _logger;

    public NbsExchangeRateFetcher(
        HttpClient http,
        IExchangeRateCacheRepository cache,
        ILogger<NbsExchangeRateFetcher> logger)
    {
        _http = http;
        _cache = cache;
        _logger = logger;
    }

    public async Task<Result<ExchangeRate, Error>> FetchRateAsync(
        DateOnly date, string currency, CancellationToken ct = default)
    {
        var upperCurrency = currency.ToUpperInvariant();
        if (!NbsCurrencies.IsSupported(upperCurrency))
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.UNSUPPORTED_CURRENCY,
                    $"Currency '{upperCurrency}' is not supported by NBS."));

        var cached = await _cache.GetAsync(date, upperCurrency, ct);
        if (cached is not null)
            return Result<ExchangeRate, Error>.Success(cached);

        var dateStr = date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
        var url = $"https://webservices.nbs.rs/CommunicationOfficeService1_3/" +
                  $"ExchangeRateXmlService.asmx/GetAllExchangeRates" +
                  $"?InputDate={dateStr}&CurrencyCodeCo=0";

        string xml;
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return Result<ExchangeRate, Error>.Failure(
                    new Error(ErrorCodes.NBS_HTTP_ERROR,
                        $"NBS returned {(int)response.StatusCode} {response.StatusCode}."));

            xml = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (
            ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.NBS_HTTP_ERROR, ex.Message));
        }

        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException ex)
        {
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.NBS_PARSE_ERROR,
                    $"Failed to parse NBS XML: {ex.Message}"));
        }

        var allRates = ParseRatesFromXml(doc, date);

        if (allRates.Count == 0)
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.RATE_NOT_FOUND,
                    string.Create(CultureInfo.InvariantCulture, $"No NBS exchange rate published for {date:yyyy-MM-dd}.")));

        try { await _cache.SaveBatchAsync(allRates, ct); }
        catch (Exception ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateException or InvalidOperationException)
        {
            _logger.NbsApiCacheWriteFailed(ex, date);
        }

        var result = allRates.FirstOrDefault(r =>
            string.Equals(r.Currency, upperCurrency, StringComparison.OrdinalIgnoreCase));

        return result is not null
            ? Result<ExchangeRate, Error>.Success(result)
            : Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.RATE_NOT_FOUND,
                    string.Create(CultureInfo.InvariantCulture, $"Currency '{upperCurrency}' not found in NBS response for {date:yyyy-MM-dd}.")));
    }

    private static List<ExchangeRate> ParseRatesFromXml(XDocument doc, DateOnly date)
    {
        var entries = doc.Descendants()
            .Where(e => e.Name.LocalName == "ExchangeRateXml")
            .ToList();

        var allRates = new List<ExchangeRate>();
        foreach (var entry in entries)
        {
            var code = entry.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "CurrencyCodeCo")?.Value;
            if (code is null || !NbsCurrencies.IsSupported(code)) continue;

            var unitStr = entry.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "Unit")?.Value;
            var middleStr = entry.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "Middle_Rate")?.Value;

            if (unitStr is null || middleStr is null) continue;

            if (!decimal.TryParse(unitStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var unit) || unit == 0) continue;
            if (!decimal.TryParse(middleStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var middle)) continue;

            var rateToRsd = middle / unit;
            if (rateToRsd <= 0) continue;

            allRates.Add(new ExchangeRate(date, code.ToUpperInvariant(), rateToRsd));
        }

        return allRates;
    }
}
