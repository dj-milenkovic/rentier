using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;

namespace Rentier.Application.Handlers;

/// <summary>
/// Imports the current and next year's Serbian public holidays from the web when they are not
/// imported yet. The next year is included because a December income's deadline falls in January.
/// </summary>
public sealed class EnsureHolidaysImportedCommandHandler
    : ICommandHandler<EnsureHolidaysImportedCommand, Result<VoidResult, Error>>
{
    private readonly IHolidayCalendarProvider _calendar;
    private readonly TimeProvider _timeProvider;

    public EnsureHolidaysImportedCommandHandler(IHolidayCalendarProvider calendar, TimeProvider timeProvider)
    {
        _calendar = calendar;
        _timeProvider = timeProvider;
    }

    public Task<Result<VoidResult, Error>> HandleAsync(
        EnsureHolidaysImportedCommand command, CancellationToken ct = default)
    {
        // Local calendar year: the holiday calendar feeds deadline math, which is local-date based.
        var currentYear = _timeProvider.GetLocalToday().Year;
        return _calendar.EnsureYearsImportedAsync([currentYear, currentYear + 1], ct);
    }
}
