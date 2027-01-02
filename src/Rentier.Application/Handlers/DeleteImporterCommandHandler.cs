using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class DeleteImporterCommandHandler
    : ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>
{
    private readonly IImporterRepository _repository;
    private readonly ILogger<DeleteImporterCommandHandler> _logger;

    public DeleteImporterCommandHandler(IImporterRepository repository, ILogger<DeleteImporterCommandHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public Task<Result<VoidResult, Error>> HandleAsync(
        DeleteImporterCommand command, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<VoidResult>(
            async () =>
            {
                await _repository.DeleteAsync(command.Id, ct);
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}
