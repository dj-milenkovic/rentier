using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetHolidayConfQueryHandler
    : IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>
{
    private readonly IHolidayRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GetHolidayConfQueryHandler> _logger;

    public GetHolidayConfQueryHandler(
        IHolidayRepository repository,
        TimeProvider timeProvider,
        ILogger<GetHolidayConfQueryHandler> logger)
    {
        _logger = logger;
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public Task<Result<HolidayConfDto, Error>> HandleAsync(
        GetHolidayConfQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<HolidayConfDto>(
            async () =>
            {
                var dto = await _repository.GetHolidayConfAsync(ct);

                if (dto.StartYear == 0 && dto.EndYear == 0)
                {
                    var currentYear = _timeProvider.GetLocalToday().Year;
                    dto = dto with { StartYear = currentYear, EndYear = currentYear + 1 };
                }

                return Result<HolidayConfDto, Error>.Success(dto);
            },
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);
}
