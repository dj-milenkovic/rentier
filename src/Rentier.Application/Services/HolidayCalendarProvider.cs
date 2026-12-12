using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Services;

/// <inheritdoc cref="IHolidayCalendarProvider"/>
public sealed class HolidayCalendarProvider : IHolidayCalendarProvider
{
    private readonly IHolidayRepository _repository;
    private readonly IHolidayImporter _importer;

    public HolidayCalendarProvider(
        IHolidayRepository repository, IHolidayImporter importer)
    {
        _repository = repository;
        _importer = importer;
    }

    public async Task<Result<VoidResult, Error>> EnsureYearsImportedAsync(
        IReadOnlyCollection<int> years, CancellationToken ct = default)
    {
        var imported = await _repository.GetImportedYearsAsync(ct);
        var failed = new List<(int Year, Error Error)>();

        foreach (var year in years.Distinct().Order())
        {
            if (imported.Contains(year))
                continue;

            var result = await _importer.ImportAsync(year, ct);
            if (!result.IsSuccess)
            {
                failed.Add((year, result.Error));
                continue;
            }

            var holidays = result.Value
                .Where(h => h.Date.Year == year)
                .Select(h => PublicHoliday.Create(h.Date, h.Name, HolidaySource.Web))
                .ToList();
            await _repository.SaveImportedYearAsync(year, holidays, ct);
        }

        if (failed.Count == 0)
            return Result<VoidResult, Error>.Success(VoidResult.Value);

        var yearList = string.Join(", ", failed.Select(f => f.Year));
        return Result<VoidResult, Error>.Failure(new Error(ErrorCodes.HOLIDAYS_UNAVAILABLE,
            $"Serbian public holidays for {yearList} are missing and could not be imported from the web " +
            $"({failed[0].Error.Message}). The filing deadline and exchange rate depend on them, so nothing " +
            "was calculated. Check the internet connection and try again."));
    }

    public async Task<Result<HolidayConf, Error>> GetCalendarForAsync(
        IEnumerable<DateOnly> incomeDates, CancellationToken ct = default)
    {
        var ensured = await EnsureYearsImportedAsync(HolidayCalendarCoverage.YearsFor(incomeDates), ct);
        if (!ensured.IsSuccess)
            return Result<HolidayConf, Error>.Failure(ensured.Error);

        return Result<HolidayConf, Error>.Success(await _repository.GetHolidayCalendarAsync(ct));
    }
}
