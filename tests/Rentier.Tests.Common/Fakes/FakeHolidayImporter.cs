using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;

namespace Rentier.Tests.Common.Fakes;

/// <summary>
/// An <see cref="IHolidayImporter"/> that never touches the network. A year set up with
/// <see cref="Returns"/> or <see cref="Fails"/> answers that way; any other year imports
/// successfully with no holidays. Records every year it was asked for.
/// </summary>
public sealed class FakeHolidayImporter : IHolidayImporter
{
    private readonly Dictionary<int, Result<IReadOnlyList<HolidayEntryDto>, Error>> _results = [];
    private readonly List<int> _requestedYears = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<int> RequestedYears
    {
        get
        {
            lock (_gate)
                return [.. _requestedYears];
        }
    }

    public FakeHolidayImporter Returns(int year, params HolidayEntryDto[] holidays)
    {
        _results[year] = Result<IReadOnlyList<HolidayEntryDto>, Error>.Success(holidays);
        return this;
    }

    public FakeHolidayImporter Fails(int year, string code = "HOLIDAY_IMPORT_FAILED")
    {
        _results[year] = Result<IReadOnlyList<HolidayEntryDto>, Error>.Failure(
            new Error(code, $"Failed to fetch holidays for {year}"));
        return this;
    }

    public Task<Result<IReadOnlyList<HolidayEntryDto>, Error>> ImportAsync(
        int year, CancellationToken cancellationToken = default)
    {
        lock (_gate)
            _requestedYears.Add(year);

        return Task.FromResult(_results.TryGetValue(year, out var result)
            ? result
            : Result<IReadOnlyList<HolidayEntryDto>, Error>.Success([]));
    }
}
