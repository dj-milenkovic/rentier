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

    public GetHolidayConfQueryHandler(IHolidayRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<Result<HolidayConfDto, Error>> HandleAsync(
        GetHolidayConfQuery query, CancellationToken ct = default)
    {
        var dto = await _repository.GetHolidayConfAsync(ct);

        // No range saved yet (the Holidays page was never saved): show the current and next year,
        // the years imported at startup.
        if (dto.StartYear == 0 && dto.EndYear == 0)
        {
            var currentYear = _timeProvider.GetLocalToday().Year;
            dto = dto with { StartYear = currentYear, EndYear = currentYear + 1 };
        }

        return Result<HolidayConfDto, Error>.Success(dto);
    }
}
