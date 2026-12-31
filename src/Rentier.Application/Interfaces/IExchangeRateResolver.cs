using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Parsing;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Interfaces;

/// <summary>
/// Resolves the exchange rate to apply for a given date and currency: the NBS middle rate for the
/// date, walking back day by day, asking NBS about each earlier date when a past date (or today, when it is not a working
/// day) has no published rate. A future date, or a working-day today whose list NBS has not
/// published yet, never walks back.
/// </summary>
/// <remarks>
/// Failure codes callers act on: <see cref="ErrorCodes.RATE_SOURCE_UNAVAILABLE"/> (temporary —
/// retry later; also today's not-yet-published list), <see cref="ErrorCodes.RATE_NOT_FOUND"/> (no
/// rate within the look-back, or a future date), <see cref="ErrorCodes.CROSS_RATE_DATE_MISMATCH"/>
/// (the statement has a broker rate for the currency, but not for the pivot rate's date),
/// <see cref="ErrorCodes.UNSUPPORTED_CURRENCY"/> (NBS does not publish the currency and no broker
/// cross-rate applied) and <see cref="ErrorCodes.INVALID_EXCHANGE_RATE"/>.
/// </remarks>
public interface IExchangeRateResolver
{
    /// <param name="brokerRates">
    /// The statement's own FX rates. Used only when NBS does not publish <paramref name="currency"/>:
    /// the rate is then synthesized as broker rate to a pivot currency × that pivot's NBS rate, both
    /// taken on the same date (the NBS pivot rate's date), and tagged <see cref="Rentier.Domain.Enums.ExchangeRateSourceType.CrossRate"/>.
    /// </param>
    Task<Result<RateResolution, Error>> ResolveAsync(
        DateOnly date,
        string currency,
        HolidayConf holidays,
        int maxLookbackDays = RateLookback.DefaultMaxLookbackDays,
        IReadOnlyList<IbkrExchangeRate>? brokerRates = null,
        CancellationToken ct = default);
}
