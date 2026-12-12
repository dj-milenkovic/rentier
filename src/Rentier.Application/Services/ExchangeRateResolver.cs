using System.Globalization;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Domain.Enums;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Rentier.Application.Logging;

namespace Rentier.Application.Services;

public sealed class ExchangeRateResolver : IExchangeRateResolver
{
    private readonly IExchangeRateFetcher _fetcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExchangeRateResolver> _logger;

    // Fetcher error codes that mean "the rate source could not be reached or read right now":
    // NBS_HTTP_ERROR (network/HTTP failure) and NBS_SCRAPE_ERROR (the web-app fallback, used
    // after the primary API failed, returned an unreadable page).
    private static readonly HashSet<string> TRANSIENT_SOURCE_ERRORS =
        new(StringComparer.OrdinalIgnoreCase) { ErrorCodes.NBS_HTTP_ERROR, ErrorCodes.NBS_SCRAPE_ERROR };

    public ExchangeRateResolver(
        IExchangeRateFetcher fetcher, TimeProvider timeProvider, ILogger<ExchangeRateResolver> logger)
    {
        _fetcher = fetcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<RateResolution, Error>> ResolveAsync(
        DateOnly date,
        string currency,
        HolidayConf holidays,
        int maxLookbackDays = BusinessDayResolver.DefaultMaxLookbackDays,
        IReadOnlyList<IbkrExchangeRate>? brokerRates = null,
        CancellationToken ct = default)
    {
        var nbs = await ResolveNbsAsync(date, currency, holidays, maxLookbackDays, ct);

        // Broker statement rates are a fallback ONLY for currencies NBS does not publish. Any other
        // failure (NBS unreachable, no rate within the look-back) must surface: NBS's own rate for
        // the currency is authoritative and may exist.
        if (nbs.IsSuccess || brokerRates is null || nbs.Error.Code != ErrorCodes.UNSUPPORTED_CURRENCY)
            return nbs;

        return await ResolveCrossRateAsync(date, currency, holidays, maxLookbackDays, brokerRates, nbs.Error, ct);
    }

    /// <summary>
    /// Synthesizes a rate for a currency NBS does not publish from the broker's rate to a pivot
    /// currency (the statement's <c>ToCurrency</c>, usually the account base currency) × the NBS
    /// rate of that pivot. Both legs must share one date: the broker row must be dated on the day
    /// whose NBS pivot rate applies (the income date, or the business day the walk-back reached).
    /// A statement without such a row fails with <see cref="ErrorCodes.CROSS_RATE_DATE_MISMATCH"/>
    /// rather than borrowing a rate from another date. Falls back to <paramref name="original"/>
    /// when no broker rate exists for the currency or the pivot has no NBS rate; a pivot whose
    /// source is unavailable defers like any NBS outage.
    /// </summary>
    private async Task<Result<RateResolution, Error>> ResolveCrossRateAsync(
        DateOnly date,
        string currency,
        HolidayConf holidays,
        int maxLookbackDays,
        IReadOnlyList<IbkrExchangeRate> brokerRates,
        Error original,
        CancellationToken ct)
    {
        var candidates = brokerRates
            .Where(r => r.FromCurrency.Equals(currency, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
            return Result<RateResolution, Error>.Failure(original);

        // A statement quotes every rate against its base currency, so the pivot is the same for
        // all rows; the income-date row (when present) decides it should a statement ever mix.
        var pivotCurrency = (candidates.Find(r => r.Date == date) ?? candidates[0]).ToCurrency;

        var pivot = await ResolveNbsAsync(date, pivotCurrency, holidays, maxLookbackDays, ct);
        if (!pivot.IsSuccess)
        {
            return pivot.Error.Code == ErrorCodes.RATE_SOURCE_UNAVAILABLE
                ? pivot
                : Result<RateResolution, Error>.Failure(original);
        }

        var legDate = pivot.Value.SourceDate;
        var brokerRate = candidates.Find(r =>
            r.Date == legDate && r.ToCurrency.Equals(pivotCurrency, StringComparison.OrdinalIgnoreCase));
        if (brokerRate is null)
        {
            _logger.CrossRateDateMismatch(currency, date, pivotCurrency, legDate);
            var available = string.Join(", ", candidates
                .Select(r => r.Date).Distinct().Order().Select(Iso));
            return Result<RateResolution, Error>.Failure(new Error(ErrorCodes.CROSS_RATE_DATE_MISMATCH,
                $"NBS does not publish {currency}, and the statement has no {currency}→{pivotCurrency} rate " +
                $"for {Iso(legDate)} (the date of the NBS {pivotCurrency} rate that applies to the income " +
                $"date {Iso(date)}). The statement only has {currency} rates for: {available}. " +
                "A rate from another date would misstate the tax base, so this income must be filed manually."));
        }

        var syntheticValue = brokerRate.Rate * pivot.Value.Rate.RateToRsd;
        if (syntheticValue <= 0)
        {
            return Result<RateResolution, Error>.Failure(
                new Error(ErrorCodes.INVALID_EXCHANGE_RATE,
                    $"Synthetic cross-rate for '{currency}' on {Iso(date)} is not positive ({syntheticValue.ToString(CultureInfo.InvariantCulture)})."));
        }

        _logger.RateResolvedByCrossRate(
            currency, date, brokerRate.Rate, brokerRate.ToCurrency, pivot.Value.Rate.RateToRsd, pivot.Value.SourceDate);

        return Result<RateResolution, Error>.Success(new RateResolution(
            new ExchangeRate(pivot.Value.SourceDate, currency, syntheticValue),
            pivot.Value.SourceDate,
            ExchangeRateSourceType.CrossRate));
    }

    private async Task<Result<RateResolution, Error>> ResolveNbsAsync(
        DateOnly date,
        string currency,
        HolidayConf holidays,
        int maxLookbackDays,
        CancellationToken ct)
    {
        // Step 1: Try exact date
        var exactResult = await _fetcher.FetchRateAsync(date, currency, ct);
        if (exactResult.IsSuccess)
        {
            return Result<RateResolution, Error>.Success(
                new RateResolution(exactResult.Value, date, ExchangeRateSourceType.Exact));
        }

        // Only a confirmed "no rate published for this date" (weekend/holiday) may fall back to
        // an earlier business day. Any other failure — notably NBS being unreachable — means the
        // exact-date rate may well exist, so falling back would apply the wrong rate.
        if (!IsNoRatePublished(exactResult.Error))
            return Result<RateResolution, Error>.Failure(Classify(exactResult.Error, currency, date));

        // "No list for this date" only means "use the previous business day's rate" for a past
        // date, or for today when NBS never publishes on it (weekend/holiday). A future date cannot
        // have income yet, and today's list may simply not be out yet: walking back would apply
        // an earlier day's rate to a date that will get (or never had) its own.
        var today = _timeProvider.GetLocalToday();
        if (date > today)
        {
            _logger.RateDateInFuture(currency, date, today);
            return Result<RateResolution, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND,
                $"No rate for {currency} on {Iso(date)}: the date is in the future (today is " +
                $"{Iso(today)}). Check the income date."));
        }

        if (date == today && holidays.IsWorkingDay(date))
        {
            _logger.RateNotYetPublished(currency, date);
            return Result<RateResolution, Error>.Failure(new Error(ErrorCodes.RATE_SOURCE_UNAVAILABLE,
                $"NBS has not published today's ({Iso(date)}) exchange rates for {currency} yet. " +
                "Try again later."));
        }

        // Step 2: Walk backward through business days
        var triedDates = new List<DateOnly> { date };
        foreach (var candidate in BusinessDayResolver.WalkBackward(date, holidays, maxLookbackDays))
        {
            ct.ThrowIfCancellationRequested();
            var fallbackResult = await _fetcher.FetchRateAsync(candidate, currency, ct);
            triedDates.Add(candidate);

            if (fallbackResult.IsSuccess)
            {
                _logger.RateResolvedByFallback(currency, date, candidate);
                return Result<RateResolution, Error>.Success(
                    new RateResolution(fallbackResult.Value, candidate, ExchangeRateSourceType.Fallback));
            }

            if (IsNoRatePublished(fallbackResult.Error))
                continue;

            // Skipping a candidate whose rate could not be determined would silently apply an
            // even older rate, so stop here.
            _logger.RateLookupStopped(currency, candidate, fallbackResult.Error.Code);
            return Result<RateResolution, Error>.Failure(Classify(fallbackResult.Error, currency, candidate));
        }

        // Step 3: Exhausted
        var triedList = string.Join(", ", triedDates.Select(Iso));
        var message = $"No rate found for {currency} on {Iso(date)}. Tried: {triedList}. " +
                      "Manually import rate or check NBS availability.";
        _logger.RateResolutionExhausted(currency, date, triedList);
        return Result<RateResolution, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, message));
    }

    // Error text quotes dates in ISO form; the OS culture's calendar (Thai, Hijri, Persian) would
    // show another year than the one the user entered (#225).
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool IsNoRatePublished(Error error)
        => string.Equals(error.Code, ErrorCodes.RATE_NOT_FOUND, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Maps a temporary rate-source failure to <see cref="ErrorCodes.RATE_SOURCE_UNAVAILABLE"/> so
    /// callers can retry later instead of treating the rate as permanently missing; other errors
    /// (unsupported currency, unparseable response) are returned unchanged.
    /// </summary>
    private static Error Classify(Error error, string currency, DateOnly date)
        => TRANSIENT_SOURCE_ERRORS.Contains(error.Code)
            ? new Error(ErrorCodes.RATE_SOURCE_UNAVAILABLE,
                $"The NBS exchange-rate service could not be reached for {currency} on {Iso(date)} " +
                $"({error.Code}: {error.Message}). Try again later.")
            : error;
}
