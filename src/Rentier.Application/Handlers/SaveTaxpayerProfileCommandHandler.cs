using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Exceptions;

namespace Rentier.Application.Handlers;

public sealed class SaveTaxpayerProfileCommandHandler
    : ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>
{
    private readonly ITaxpayerProfileRepository _repository;
    private readonly ILogger<SaveTaxpayerProfileCommandHandler> _logger;

    public SaveTaxpayerProfileCommandHandler(ITaxpayerProfileRepository repository, ILogger<SaveTaxpayerProfileCommandHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public Task<Result<VoidResult, Error>> HandleAsync(
        SaveTaxpayerProfileCommand command, CancellationToken ct = default)
    {
        if (FindInvalidText(command) is { } invalidText)
            return Task.FromResult(Result<VoidResult, Error>.Failure(invalidText));

        return HandlerHelper.ExecuteAsync<VoidResult>(
            async () =>
            {
                var existing = await _repository.GetAsync(ct);
                var id = existing?.Id ?? Guid.NewGuid();
                var profile = new TaxpayerProfile(
                    id,
                    command.Jmbg,
                    command.FullName,
                    command.Address,
                    command.OpstinaCode,
                    command.PhoneNumber,
                    command.Email);

                await _repository.SaveAsync(profile, ct);
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            },
            ErrorCodes.DOMAIN_ERROR,
            _logger);
    }

    private static Error? FindInvalidText(SaveTaxpayerProfileCommand command) =>
        SavedText.Validate(command.FullName, ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME, "taxpayer full name")
        ?? SavedText.Validate(command.Address, ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_ADDRESS, "taxpayer address")
        ?? SavedText.Validate(command.PhoneNumber, ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER, "taxpayer phone number")
        ?? SavedText.Validate(command.Email, ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_EMAIL, "taxpayer email");
}
