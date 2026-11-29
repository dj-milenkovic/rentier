using Rentier.Domain.Enums;

namespace Rentier.Application.Filings;

/// <summary>
/// The identity of an income event for duplicate/correction detection: two events with the same
/// key are the same payment, so at most one filing may exist for it.
/// </summary>
/// <remarks>
/// Currency and income type are part of the identity: a broker paying USD and EUR credit interest
/// on the same day (or a dividend and interest from one entity on one day) is two income events,
/// two filings. The paying entity and currency are compared case-insensitively (ASCII).
/// </remarks>
public sealed record IncomeEventKey(
    Guid TaxpayerProfileId,
    IncomeType IncomeType,
    string PayingEntity,
    DateOnly IncomeDate,
    string Currency)
{
    /// <summary>The key of <paramref name="incomeEvent"/> for <paramref name="taxpayerProfileId"/>.</summary>
    public static IncomeEventKey For(Guid taxpayerProfileId, IncomeEvent incomeEvent)
        => new(taxpayerProfileId, incomeEvent.IncomeType, incomeEvent.PayingEntity, incomeEvent.Date, incomeEvent.Currency);
}
