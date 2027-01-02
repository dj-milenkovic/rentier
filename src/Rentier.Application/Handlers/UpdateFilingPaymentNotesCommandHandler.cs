using System.Globalization;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;

namespace Rentier.Application.Handlers;

public sealed class UpdateFilingPaymentNotesCommandHandler
    : ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>
{
    private readonly IFilingRepository _filings;

    public UpdateFilingPaymentNotesCommandHandler(IFilingRepository filings) => _filings = filings;

    public async Task<Result<VoidResult, Error>> HandleAsync(
        UpdateFilingPaymentNotesCommand command, CancellationToken ct = default)
    {
        var filing = await _filings.GetByIdAsync(command.FilingId, ct);
        if (filing is null)
            return Failure(Error.NotFound($"Filing {command.FilingId} not found."));

        if (!FilingLifecycle.AcceptsPaymentNotesEdit(filing.Status, filing.PaymentNotes))
            return Failure(new Error(ErrorCodes.FILING_NOTES_LOCKED, "Payment notes can no longer be changed."));

        var notes = Filing.NormalizePaymentNotes(command.PaymentNotes);
        if (notes?.Length > Filing.PAYMENT_NOTES_MAX_LENGTH)
            return Failure(new Error(ErrorCodes.FILING_NOTES_TOO_LONG, string.Create(
                CultureInfo.InvariantCulture,
                $"PaymentNotes must not exceed {Filing.PAYMENT_NOTES_MAX_LENGTH} characters.")));

        if (SavedText.Validate(notes, ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES, "payment notes") is { } invalidText)
            return Failure(invalidText);

        var checkedStatus = filing.Status;
        var checkedNotes = filing.PaymentNotes;
        try
        {
            filing.EditPaymentNotes(notes);
        }
        catch (DomainException ex)
        {
            return Failure(Error.Domain(ex.Message));
        }

        return await _filings.TryUpdatePaymentNotesAsync(filing, checkedStatus, checkedNotes, ct)
            ? Result<VoidResult, Error>.Success(VoidResult.Value)
            : Failure(new Error(ErrorCodes.FILING_NOTES_STALE, "The filing was changed or deleted; nothing was saved."));
    }

    private static Result<VoidResult, Error> Failure(Error error) => Result<VoidResult, Error>.Failure(error);
}
