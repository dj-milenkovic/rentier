namespace Rentier.Domain.ValueObjects;

/// <summary>
/// Optional provenance metadata for <see cref="Entities.Filing.CreateFromIncome"/>:
/// the source report and exchange-rate/ticker/notes context, when known.
/// </summary>
/// <param name="IncomeCurrency">
/// ISO 4217 code of the currency the income was paid in. Part of the income event's identity for
/// duplicate detection (USD and EUR interest from one broker on one day are two events).
/// </param>
public sealed record FilingProvenance(
    Guid? ReportId = null,
    DateOnly? ExchangeRateSourceDate = null,
    Rentier.Domain.Enums.ExchangeRateSourceType? ExchangeRateSourceType = null,
    string? Ticker = null,
    string? PaymentNotes = null,
    string? IncomeCurrency = null);
