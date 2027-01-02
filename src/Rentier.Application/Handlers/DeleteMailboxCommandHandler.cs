using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Application.Logging;

namespace Rentier.Application.Handlers;

public sealed class DeleteMailboxCommandHandler
    : ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>
{
    private readonly IMailboxRepository _repository;
    private readonly ICredentialStore _credentials;
    private readonly ILogger<DeleteMailboxCommandHandler> _logger;

    public DeleteMailboxCommandHandler(
        IMailboxRepository repository,
        ICredentialStore credentials,
        ILogger<DeleteMailboxCommandHandler> logger)
    {
        _repository = repository;
        _credentials = credentials;
        _logger = logger;
    }

    public Task<Result<VoidResult, Error>> HandleAsync(
        DeleteMailboxCommand command, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<VoidResult>(
            async () =>
            {
                var credResult = await _credentials.DeleteCredentialAsync(
                    CredentialKeys.MailboxPassword(command.Id), ct);

                if (!credResult.IsSuccess && credResult.Error.Code != ErrorCodes.CREDENTIAL_NOT_FOUND)
                {
                    _logger.MailboxCredentialDeleteFailed(command.Id, credResult.Error.Code);
                }

                await _repository.DeleteAsync(command.Id, ct);
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}

