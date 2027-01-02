using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetTaxpayerProfileQueryHandler
    : IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>
{
    private readonly ITaxpayerProfileRepository _repository;
    private readonly ILogger<GetTaxpayerProfileQueryHandler> _logger;

    public GetTaxpayerProfileQueryHandler(ITaxpayerProfileRepository repository, ILogger<GetTaxpayerProfileQueryHandler> logger)
    {
        _logger = logger;
        _repository = repository;
    }

    public Task<Result<TaxpayerProfileDto?, Error>> HandleAsync(
        GetTaxpayerProfileQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<TaxpayerProfileDto?>(
            async () =>
            {
                var profile = await _repository.GetAsync(ct);
                if (profile is null)
                    return Result<TaxpayerProfileDto?, Error>.Success(null);

                var dto = new TaxpayerProfileDto(
                    profile.Id,
                    profile.Jmbg,
                    profile.FullName,
                    profile.Address,
                    profile.OpstinaCode,
                    profile.PhoneNumber,
                    profile.Email);

                return Result<TaxpayerProfileDto?, Error>.Success(dto);
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}
