using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.Repositories;

public sealed class HolidayRepository(IDbContextFactory<AppDbContext> dbFactory, ILogger<HolidayRepository> logger)
    : IHolidayRepository
{
    public async Task<HolidayConfDto> GetHolidayConfAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var holidays = await db.PublicHolidays
            .AsNoTracking()
            .OrderBy(h => h.Date)
            .Select(h => new HolidayEntryDto(h.Date, h.Name, h.Source))
            .ToListAsync(cancellationToken);

        var yearRange = await db.HolidayYearRange
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == HolidayYearRange.SingletonId, cancellationToken);

        return new HolidayConfDto(holidays, yearRange?.StartYear ?? 0, yearRange?.EndYear ?? 0);
    }

    public async Task<IReadOnlySet<int>> GetImportedYearsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var years = await db.HolidayImportedYears
            .AsNoTracking()
            .Select(y => y.Year)
            .ToListAsync(cancellationToken);
        return years.ToHashSet();
    }

    public async Task SaveImportedYearAsync(
        int year,
        IReadOnlyList<PublicHoliday> holidays,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // One transaction: the rows and the year marker commit together. Should two imports of one
        // year race past the check below, the year's primary key fails the second one, which then
        // rolls back without adding duplicate rows.
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        if (await db.HolidayImportedYears.AnyAsync(y => y.Year == year, cancellationToken))
            return;

        var storedDates = (await db.PublicHolidays
            .Where(h => h.Year == year)
            .Select(h => h.Date)
            .ToListAsync(cancellationToken)).ToHashSet();

        // An existing row on the same date wins: it may be one the user entered or edited.
        db.PublicHolidays.AddRange(holidays.Where(h => storedDates.Add(h.Date)));
        db.HolidayImportedYears.Add(new HolidayImportedYear(year));

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<bool> SaveHolidaysAsync(
        IReadOnlyList<PublicHoliday> holidays,
        HolidayYearRange yearRange,
        string expectedRevision,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Checked in the same transaction as the delete, so an import cannot commit in between.
            var stored = await db.PublicHolidays
                .AsNoTracking()
                .Select(h => new HolidayEntryDto(h.Date, h.Name, h.Source))
                .ToListAsync(cancellationToken);
            if (HolidayRevision.Of(stored) != expectedRevision)
            {
                logger.HolidaySaveStale();
                await tx.RollbackAsync(cancellationToken);
                return false;
            }

            await db.PublicHolidays.ExecuteDeleteAsync(cancellationToken);
            db.PublicHolidays.AddRange(holidays);

            var rangeExists = await db.HolidayYearRange
                .AnyAsync(r => r.Id == HolidayYearRange.SingletonId, cancellationToken);

            if (rangeExists)
            {
                await db.HolidayYearRange
                    .Where(r => r.Id == HolidayYearRange.SingletonId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.StartYear, yearRange.StartYear)
                        .SetProperty(r => r.EndYear, yearRange.EndYear),
                        cancellationToken);
            }
            else
            {
                db.HolidayYearRange.Add(yearRange);
            }

            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            try
            {
                await tx.RollbackAsync(cancellationToken);
            }
            catch (Exception rollbackEx)
            {
                // Rollback failure is logged but not rethrown — the original exception is the root cause.
                logger.HolidayRollbackFailed(rollbackEx);
            }
            throw;
        }
    }
}
