using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetImportersQueryHandler
    : IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>
{
    private readonly IImporterRepository _repository;
    private readonly ILogger<GetImportersQueryHandler> _logger;

    public GetImportersQueryHandler(IImporterRepository repository, ILogger<GetImportersQueryHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public Task<Result<IReadOnlyList<ImporterDto>, Error>> HandleAsync(
        GetImportersQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<IReadOnlyList<ImporterDto>>(
            async () =>
            {
                var importers = await _repository.GetAllAsync(ct);
                var list = importers.Select(i => new ImporterDto(
                    i.Id,
                    i.DisplayName,
                    i.ReportType,
                    i.TaxpayerProfileId,
                    i.MailboxId,
                    i.FromFilter,
                    i.SubjectFilter,
                    i.AttachmentRegex,
                    i.PaymentNotes,
                    i.ExpectedAccountIds)).ToList();
                return Result<IReadOnlyList<ImporterDto>, Error>.Success(list.AsReadOnly());
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}
