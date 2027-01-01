using Rentier.Domain.Enums;

namespace Rentier.Application.DTOs;

public sealed record FilingRowDto(
    Guid Id,
    FilingStatus Status,
    IncomeType IncomeType,
    string PayingEntity,
    DateOnly FilingDeadline,
    decimal TaxPayable,
    string? PaymentReference,
    string? PaymentNotes = null,
    bool CanEditPaymentNotes = false);
