using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Handlers;

public sealed class UpdateImporterCommandHandler
    : ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>
{
    private readonly IImporterRepository _repository;
    private readonly ILogger<UpdateImporterCommandHandler> _logger;

    public UpdateImporterCommandHandler(IImporterRepository repository, ILogger<UpdateImporterCommandHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public async Task<Result<VoidResult, Error>> HandleAsync(
        UpdateImporterCommand command, CancellationToken ct = default)
    {
        var importer = await _repository.GetByIdAsync(command.Id, ct);
        if (importer is null)
            return Result<VoidResult, Error>.Failure(
                new Error(ErrorCodes.IMPORTER_NOT_FOUND, $"Importer {command.Id} not found."));

        if (AttachmentPattern.Validate(command.AttachmentRegex) is { } invalidPattern)
            return Result<VoidResult, Error>.Failure(invalidPattern);

        if (SavedText.Validate(command.PaymentNotes, ErrorCodes.IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES, "payment notes") is { } invalidText)
            return Result<VoidResult, Error>.Failure(invalidText);

        if (ExpectedAccountsInput.Validate(command.ExpectedAccountIds) is { } invalidAccounts)
            return Result<VoidResult, Error>.Failure(invalidAccounts);

        return await HandlerHelper.ExecuteAsync<VoidResult>(
            async () =>
            {
                importer.UpdateDetails(new ImporterDetails(
                    command.DisplayName,
                    command.ReportType,
                    command.TaxpayerProfileId,
                    command.MailboxId,
                    command.FromFilter,
                    command.SubjectFilter,
                    command.AttachmentRegex,
                    command.PaymentNotes));
                importer.SetExpectedAccounts(command.ExpectedAccountIds);

                await _repository.UpdateAsync(importer, ct);
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
    }
}
