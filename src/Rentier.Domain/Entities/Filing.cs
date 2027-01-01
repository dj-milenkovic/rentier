using System.Globalization;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;

namespace Rentier.Domain.Entities;

/// <summary>
/// Represents a PP-OPO tax filing. Aggregate root.
/// Enforces the Init → Filed → Paid state machine.
/// TaxPeriod is DateOnly per constitution Principle III.
/// </summary>
public sealed class Filing
{
    public const int PAYMENT_NOTES_MAX_LENGTH = 4000;

    public Guid Id { get; private set; }
    public Guid TaxpayerProfileId { get; private set; }
    public DateOnly TaxPeriod { get; private set; }
    public FilingStatus Status { get; private set; }
    public IncomeType IncomeType { get; private set; }
    public string PayingEntity { get; private set; } = string.Empty;
    public DateOnly IncomeDate { get; private set; }
    public decimal GrossIncomeRsd { get; private set; }
    public decimal WhtPaidRsd { get; private set; }
    public decimal GrossTaxPayableRsd { get; private set; }
    public decimal TaxPayableRsd { get; private set; }
    public DateOnly FilingDeadline { get; private set; }
    public Guid? ReportId { get; private set; }
    public string? PaymentReference { get; private set; }
    public DateOnly? ExchangeRateSourceDate { get; private set; }
    public ExchangeRateSourceType? ExchangeRateSourceType { get; private set; }
    public string? Ticker { get; private set; }
    public string? PaymentNotes { get; private set; }

    /// <summary>
    /// ISO 4217 code (upper-case) of the currency the income was paid in. Null for filings created
    /// before the currency was recorded (migration 0017); such a filing matches an income event in
    /// any currency for duplicate detection.
    /// </summary>
    public string? IncomeCurrency { get; private set; }

    private Filing() { }

    // Internal constructor used for EF Core hydration and test seeding.
    // Does NOT enforce CreateFromIncome invariants by design — EF hydrates
    // persisted data that was already validated on creation.
    internal Filing(Guid id, Guid taxpayerProfileId, DateOnly taxPeriod, FilingStatus status = FilingStatus.Init)
    {
        Id = id;
        TaxpayerProfileId = taxpayerProfileId;
        TaxPeriod = taxPeriod;
        Status = status;
    }

    public static Filing CreateFromIncome(
        FilingInfo info,
        Guid taxpayerProfileId,
        DateOnly filingDeadline,
        FilingProvenance provenance)
    {
        if (string.IsNullOrWhiteSpace(info.PayingEntity))
            throw new DomainException("PayingEntity must not be empty");
        if (info.GrossIncomeRsd < 0)
            throw new DomainException("GrossIncomeRsd must not be negative");
        if (info.WhtPaidRsd < 0)
            throw new DomainException("WhtPaidRsd must not be negative");
        if (info.GrossTaxPayableRsd < 0)
            throw new DomainException("GrossTaxPayableRsd must not be negative");
        if (info.TaxPayableRsd < 0)
            throw new DomainException("TaxPayableRsd must not be negative");

        var expectedTaxPayable = Math.Max(info.GrossTaxPayableRsd - info.WhtPaidRsd, 0m);
        if (info.TaxPayableRsd != expectedTaxPayable)
            throw new DomainException(
                string.Create(CultureInfo.InvariantCulture, $"TaxPayableRsd ({info.TaxPayableRsd}) must equal Math.Max(GrossTaxPayable - WhtPaid, 0) = {expectedTaxPayable}."));

        var trimmedEntity = info.PayingEntity.Trim();
        if (trimmedEntity.Length > 200)
            throw new DomainException("PayingEntity must not exceed 200 characters.");
        var trimmedTicker = provenance.Ticker?.Trim();
        if (string.IsNullOrEmpty(trimmedTicker))
            trimmedTicker = null;
        if (trimmedTicker?.Length > 20)
            throw new DomainException("Ticker must not exceed 20 characters.");
        var trimmedPaymentNotes = NormalizePaymentNotes(provenance.PaymentNotes);
        EnsurePaymentNotesLength(trimmedPaymentNotes);
        var incomeCurrency = NormalizeCurrency(provenance.IncomeCurrency);

        return new Filing
        {
            Id = Guid.NewGuid(),
            TaxpayerProfileId = taxpayerProfileId,
            TaxPeriod = info.IncomeDate,
            Status = FilingStatus.Init,
            IncomeType = info.IncomeType,
            PayingEntity = trimmedEntity,
            IncomeDate = info.IncomeDate,
            GrossIncomeRsd = info.GrossIncomeRsd,
            WhtPaidRsd = info.WhtPaidRsd,
            GrossTaxPayableRsd = info.GrossTaxPayableRsd,
            TaxPayableRsd = info.TaxPayableRsd,
            FilingDeadline = filingDeadline,
            ReportId = provenance.ReportId,
            ExchangeRateSourceDate = provenance.ExchangeRateSourceDate,
            ExchangeRateSourceType = provenance.ExchangeRateSourceType,
            Ticker = trimmedTicker,
            PaymentNotes = trimmedPaymentNotes,
            IncomeCurrency = incomeCurrency,
        };
    }

    /// <summary>The form payment notes are stored in: trimmed, and null when blank.</summary>
    public static string? NormalizePaymentNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static void EnsurePaymentNotesLength(string? notes)
    {
        if (notes?.Length > PAYMENT_NOTES_MAX_LENGTH)
            throw new DomainException(string.Create(
                CultureInfo.InvariantCulture, $"PaymentNotes must not exceed {PAYMENT_NOTES_MAX_LENGTH} characters."));
    }

    /// <summary>Trims and upper-cases an ISO 4217 code; null or blank stays null.</summary>
    private static string? NormalizeCurrency(string? currency)
    {
        var trimmed = currency?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        if (trimmed.Length != 3 || !trimmed.All(char.IsAsciiLetter))
            throw new DomainException($"IncomeCurrency must be a 3-letter ISO 4217 code, got '{trimmed}'.");
        return trimmed.ToUpperInvariant();
    }

    /// <summary>
    /// Advance the filing status. Only Init→Filed and Filed→Paid are permitted.
    /// Any other transition throws DomainException.
    /// </summary>
    public void AdvanceStatus(FilingStatus newStatus)
    {
        if (FilingLifecycle.NextStatus(Status) != newStatus)
            throw new DomainException($"Invalid Filing status transition: {Status} → {newStatus}");

        Status = newStatus;
    }

    /// <summary>
    /// Replaces the payment notes, trimmed and null when blank. Throws DomainException, leaving the
    /// filing unchanged, when <see cref="FilingLifecycle.AcceptsPaymentNotesEdit"/> refuses the edit,
    /// or the text is too long or holds a character a PP-OPO XML file cannot carry.
    /// </summary>
    public void EditPaymentNotes(string? notes)
    {
        if (!FilingLifecycle.AcceptsPaymentNotesEdit(Status, PaymentNotes))
            throw new DomainException(
                $"Payment notes can no longer be changed (current status: {Status}).");
        var normalized = NormalizePaymentNotes(notes);
        EnsurePaymentNotesLength(normalized);
        EnsurePaymentNotesCharacters(normalized);
        PaymentNotes = normalized;
    }

    private static void EnsurePaymentNotesCharacters(string? notes)
    {
        if (notes is null)
            return;

        var index = XmlText.IndexOfInvalidCharacter(notes);
        if (index >= 0)
            throw new DomainException(string.Create(
                CultureInfo.InvariantCulture,
                $"PaymentNotes contain U+{(int)notes[index]:X4} at position {index + 1}, which a PP-OPO XML file cannot hold."));
    }

    /// <summary>
    /// Sets the payment reference. Trims whitespace, stores null when empty after trim.
    /// Throws DomainException when the value exceeds 200 characters, or when a reference is set
    /// on a filing that has not been filed yet (clearing is always allowed).
    /// </summary>
    public void SetPaymentReference(string? reference)
    {
        var trimmed = reference?.Trim();
        if (trimmed?.Length > 200)
            throw new DomainException("PaymentReference must not exceed 200 characters.");
        if (!string.IsNullOrEmpty(trimmed) && !FilingLifecycle.AcceptsPaymentReference(Status))
            throw new DomainException(
                $"A payment reference can only be set once the filing is filed (current status: {Status}).");
        PaymentReference = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
