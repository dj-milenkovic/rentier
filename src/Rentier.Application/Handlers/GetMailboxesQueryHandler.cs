using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetMailboxesQueryHandler
    : IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>
{
    private readonly IMailboxRepository _repository;
    private readonly ILogger<GetMailboxesQueryHandler> _logger;

    public GetMailboxesQueryHandler(IMailboxRepository repository, ILogger<GetMailboxesQueryHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public Task<Result<IReadOnlyList<MailboxDto>, Error>> HandleAsync(
        GetMailboxesQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<IReadOnlyList<MailboxDto>>(
            async () =>
            {
                var mailboxes = await _repository.GetAllAsync(ct);
                var list = mailboxes.Select(m => new MailboxDto(
                    m.Id,
                    m.Host,
                    m.Port,
                    m.Username,
                    m.Cursor is Domain.ValueObjects.MailboxCursor.SyncedTo s ? s.Date : null,
                    m.Cursor is Domain.ValueObjects.MailboxCursor.SyncedTo s2 ? s2.Uid : null)).ToList();
                return Result<IReadOnlyList<MailboxDto>, Error>.Success(list.AsReadOnly());
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}
