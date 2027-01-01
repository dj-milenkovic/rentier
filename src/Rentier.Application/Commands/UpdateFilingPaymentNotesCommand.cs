namespace Rentier.Application.Commands;

public sealed record UpdateFilingPaymentNotesCommand(Guid FilingId, string? PaymentNotes);
