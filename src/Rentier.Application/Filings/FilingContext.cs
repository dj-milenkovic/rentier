using Rentier.Application.Parsing;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Filings;

/// <summary>Where an income event's filing belongs, and what is needed to compute it.</summary>
/// <param name="TaxpayerProfileId">The taxpayer the filing is for.</param>
/// <param name="Holidays">Serbian holiday calendar (deadline shift and the exchange-rate today rule).</param>
/// <param name="ReportId">The statement the event came from; null for manual entries.</param>
/// <param name="BrokerRates">The statement's FX rates, for currencies NBS does not publish.</param>
/// <param name="PaymentNotes">
/// Text for PP-OPO field 3.3 ("Ostalo") that applies now: the importer's notes for a statement
/// import, the user's entry for a manual filing. Snapshotted onto the filing so a later edit of the
/// importer never changes an already-created filing's export.
/// </param>
public sealed record FilingContext(
    Guid TaxpayerProfileId,
    HolidayConf Holidays,
    Guid? ReportId = null,
    IReadOnlyList<IbkrExchangeRate>? BrokerRates = null,
    string? PaymentNotes = null);
