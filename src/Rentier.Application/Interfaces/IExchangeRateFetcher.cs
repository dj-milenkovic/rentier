using Rentier.Application.Common;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Interfaces;

/// <summary>
/// Fetches the NBS official middle rate from the list NBS formed on <c>date</c>. Checks the local cache
/// first, then the NBS web app. Returns <c>RATE_NOT_FOUND</c> when NBS formed no list on that date, or
/// refuses a date on or after today. Unreadable responses are <c>NBS_SCRAPE_ERROR</c>.
/// </summary>
public interface IExchangeRateFetcher
{
    Task<Result<ExchangeRate, Error>> FetchRateAsync(
        DateOnly date, string currency, CancellationToken ct = default);
}
