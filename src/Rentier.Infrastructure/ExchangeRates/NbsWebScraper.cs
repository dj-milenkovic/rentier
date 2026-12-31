using System.Globalization;
using AngleSharp;
using AngleSharp.Dom;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.ExchangeRates;

public sealed class NbsWebScraper : IExchangeRateFetcher
{
    private readonly HttpClient _http;
    private readonly IExchangeRateCacheRepository _cache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NbsWebScraper> _logger;

    public NbsWebScraper(
        HttpClient http,
        IExchangeRateCacheRepository cache,
        TimeProvider timeProvider,
        ILogger<NbsWebScraper> logger)
    {
        _http = http;
        _cache = cache;
        _timeProvider = timeProvider;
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
        {
            _logger.NbsCacheHit(upperCurrency, date);
            return Result<ExchangeRate, Error>.Success(cached);
        }

        _logger.NbsCacheMiss(upperCurrency, date);

        var dateStr = date.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture);
        var url = $"https://webappcenter.nbs.rs/ExchangeRateWebApp/ExchangeRate/IndexByDate" +
                  $"?isSearchExecuted=true&Date={dateStr}&ExchangeRateListTypeID=3";

        string html;
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.NbsHttpError((int)response.StatusCode, date);
                return Result<ExchangeRate, Error>.Failure(
                    new Error(ErrorCodes.NBS_HTTP_ERROR,
                        string.Create(CultureInfo.InvariantCulture, $"NBS web app returned {(int)response.StatusCode} for {date:yyyy-MM-dd}.")));
            }

            html = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (
            ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.NbsRequestFailed(ex, date);
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.NBS_HTTP_ERROR, ex.Message));
        }

        try
        {
            var config = Configuration.Default;
            var context = BrowsingContext.New(config);
            var document = await context.OpenAsync(req => req.Content(html), ct);

            var page = NbsRatePage.Parse(document, date);

            return page.Kind switch
            {
                NbsRatePageKind.List => await ReadListAsync(page, date, upperCurrency, ct),
                NbsRatePageKind.Refused => ReadRefusal(date),
                _ => UnreadablePage(date, page.Problem),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.NbsParseFailed(ex, date);
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.NBS_SCRAPE_ERROR, $"Failed to parse NBS web app HTML: {ex.Message}"));
        }
    }

    private async Task<Result<ExchangeRate, Error>> ReadListAsync(
        NbsRatePageResult page, DateOnly date, string currency, CancellationToken ct)
    {
        _logger.NbsRatesParsed(page.Rows.Count, date);

        var formationDate = page.FormationDate!.Value;
        if (formationDate < date)
        {
            _logger.NbsNoListFormed(date, formationDate);
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.RATE_NOT_FOUND,
                    string.Create(CultureInfo.InvariantCulture, $"NBS formed no list on {date:yyyy-MM-dd}.")));
        }

        var requested = page.Rows.Where(r => r.Code == currency).ToList();
        if (requested is not [{ RateToRsd: { } rate }])
        {
            _logger.NbsRequestedRateUnreadable(date, currency);
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.NBS_SCRAPE_ERROR,
                    string.Create(CultureInfo.InvariantCulture, $"NBS list for {date:yyyy-MM-dd} has no single readable {currency} rate.")));
        }

        await CacheReadableRowsAsync(page.Rows, date, ct);

        return Result<ExchangeRate, Error>.Success(new ExchangeRate(date, currency, rate));
    }

    private async Task CacheReadableRowsAsync(IReadOnlyList<NbsRateRow> rows, DateOnly date, CancellationToken ct)
    {
        var cacheable = rows
            .GroupBy(r => r.Code)
            .Where(g => g.Count() == 1 && NbsCurrencies.IsSupported(g.Key) && g.Single().RateToRsd is not null)
            .Select(g => new ExchangeRate(date, g.Key, g.Single().RateToRsd!.Value))
            .ToList();

        try
        {
            await _cache.SaveBatchAsync(cacheable, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.NbsCacheWriteFailed(ex, cacheable.Count, date);
        }
    }

    private Result<ExchangeRate, Error> ReadRefusal(DateOnly date)
    {
        _logger.NbsRefusedDate(date);
        if (date >= _timeProvider.GetLocalToday())
            return Result<ExchangeRate, Error>.Failure(
                new Error(ErrorCodes.RATE_NOT_FOUND,
                    string.Create(CultureInfo.InvariantCulture, $"NBS has no list for {date:yyyy-MM-dd}.")));

        return Result<ExchangeRate, Error>.Failure(
            new Error(ErrorCodes.NBS_SCRAPE_ERROR,
                string.Create(CultureInfo.InvariantCulture, $"NBS web app refused the past date {date:yyyy-MM-dd}.")));
    }

    private Result<ExchangeRate, Error> UnreadablePage(DateOnly date, string? problem)
    {
        _logger.NbsPageUnreadable(date, problem ?? "unknown");
        return Result<ExchangeRate, Error>.Failure(
            new Error(ErrorCodes.NBS_SCRAPE_ERROR,
                string.Create(CultureInfo.InvariantCulture, $"NBS web app page for {date:yyyy-MM-dd} is not a readable rate list.")));
    }
}
