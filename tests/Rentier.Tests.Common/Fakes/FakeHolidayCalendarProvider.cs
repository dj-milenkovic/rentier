using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Domain.ValueObjects;

namespace Rentier.Tests.Common.Fakes;

/// <summary>
/// An <see cref="IHolidayCalendarProvider"/> that never imports: it returns a fixed calendar (empty
/// by default), or fails every call with <paramref name="failure"/>. Records the income dates and
/// years it was asked for.
/// </summary>
public sealed class FakeHolidayCalendarProvider(HolidayConf? calendar = null, Error? failure = null)
    : IHolidayCalendarProvider
{
    private readonly HolidayConf _calendar = calendar ?? new HolidayConf([]);

    public List<DateOnly> RequestedDates { get; } = [];
    public List<int> RequestedYears { get; } = [];

    public static FakeHolidayCalendarProvider Failing(string message = "Holidays could not be imported") =>
        new(failure: new Error(ErrorCodes.HOLIDAYS_UNAVAILABLE, message));

    public Task<Result<VoidResult, Error>> EnsureYearsImportedAsync(
        IReadOnlyCollection<int> years, CancellationToken ct = default)
    {
        RequestedYears.AddRange(years);
        return Task.FromResult(failure is null
            ? Result<VoidResult, Error>.Success(VoidResult.Value)
            : Result<VoidResult, Error>.Failure(failure));
    }

    public Task<Result<HolidayConf, Error>> GetCalendarForAsync(
        IEnumerable<DateOnly> incomeDates, CancellationToken ct = default)
    {
        RequestedDates.AddRange(incomeDates);
        return Task.FromResult(failure is null
            ? Result<HolidayConf, Error>.Success(_calendar)
            : Result<HolidayConf, Error>.Failure(failure));
    }
}
