using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rentier.Application.DTOs;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Xunit;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public class HolidayRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private HolidayRepository _repository = null!;

    [Fact]
    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        _repository = new HolidayRepository(new TestDbContextFactory(_connection), Microsoft.Extensions.Logging.Abstractions.NullLogger<HolidayRepository>.Instance);
    }

    [Fact]
    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    /// <summary>A page save that has seen the rows stored right now (its revision is current).</summary>
    private async Task SaveOverStoredAsync(
        IReadOnlyList<PublicHoliday> holidays, HolidayYearRange yearRange, CancellationToken ct)
    {
        var revision = (await _repository.GetHolidayConfAsync(ct)).Revision;
        var saved = await _repository.SaveHolidaysAsync(holidays, yearRange, revision, ct);
        saved.Should().BeTrue("the revision was read just before the save");
    }

    [Fact]
    public async Task GetHolidayConfAsync_EmptyDatabase_ReturnsEmptyDto()
    {
        var dto = await _repository.GetHolidayConfAsync(TestContext.Current.CancellationToken);

        dto.Holidays.Should().BeEmpty();
        dto.StartYear.Should().Be(0);
        dto.EndYear.Should().Be(0);
    }

    [Fact]
    public async Task GetHolidayConfAsync_WithData_ReturnsSortedDtoAndRange()
    {
        var yearRange = new HolidayYearRange(2025, 2028);
        var h1 = PublicHoliday.Create(new DateOnly(2025, 6, 28), "Vidovdan");
        var h2 = PublicHoliday.Create(new DateOnly(2025, 1, 1), "Nova godina");
        var h3 = PublicHoliday.Create(new DateOnly(2025, 5, 1), "Praznik rada");

        await SaveOverStoredAsync(new[] { h1, h2, h3 }, yearRange, TestContext.Current.CancellationToken);

        var dto = await _repository.GetHolidayConfAsync(TestContext.Current.CancellationToken);

        dto.Holidays.Should().HaveCount(3);
        dto.Holidays[0].Date.Should().Be(new DateOnly(2025, 1, 1));
        dto.Holidays[1].Date.Should().Be(new DateOnly(2025, 5, 1));
        dto.Holidays[2].Date.Should().Be(new DateOnly(2025, 6, 28));
        dto.StartYear.Should().Be(2025);
        dto.EndYear.Should().Be(2028);
    }

    [Fact]
    public async Task SaveHolidaysAsync_WithExistingRows_ReplacesAll()
    {
        var yearRange1 = new HolidayYearRange(2025, 2028);
        var h1 = PublicHoliday.Create(new DateOnly(2025, 1, 1), "Nova godina");
        var h2 = PublicHoliday.Create(new DateOnly(2025, 1, 7), "Božić");
        await SaveOverStoredAsync(new[] { h1, h2 }, yearRange1, TestContext.Current.CancellationToken);

        var yearRange2 = new HolidayYearRange(2026, 2029);
        var newHoliday = PublicHoliday.Create(new DateOnly(2026, 1, 1), "Nova godina 2026");
        await SaveOverStoredAsync(new[] { newHoliday }, yearRange2, TestContext.Current.CancellationToken);

        var dto = await _repository.GetHolidayConfAsync(TestContext.Current.CancellationToken);
        dto.Holidays.Should().HaveCount(1);
        dto.Holidays[0].Name.Should().Be("Nova godina 2026");
        dto.StartYear.Should().Be(2026);
    }

    [Fact]
    public async Task SaveHolidaysAsync_KeepsEachRowsSource()
    {
        var ct = TestContext.Current.CancellationToken;
        await SaveOverStoredAsync(
            [
                PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web),
                PublicHoliday.Create(new DateOnly(2027, 6, 1), "Company day off"),
            ],
            new HolidayYearRange(2027, 2027), ct);

        var dto = await _repository.GetHolidayConfAsync(ct);

        dto.Holidays.Select(h => (h.Date, h.Source)).Should().Equal(
            (new DateOnly(2027, 4, 30), HolidaySource.Web),
            (new DateOnly(2027, 6, 1), HolidaySource.Manual));
    }

    [Fact]
    public async Task GetImportedYearsAsync_EmptyDatabase_ReturnsEmpty()
    {
        var years = await _repository.GetImportedYearsAsync(TestContext.Current.CancellationToken);

        years.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveImportedYearAsync_NewYear_AddsHolidaysAndMarksYearImported()
    {
        var ct = TestContext.Current.CancellationToken;

        await _repository.SaveImportedYearAsync(2027,
            [
                PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web),
                PublicHoliday.Create(new DateOnly(2027, 5, 4), "Labor Day Holiday", HolidaySource.Web),
            ], ct);

        (await _repository.GetImportedYearsAsync(ct)).Should().BeEquivalentTo([2027]);
        var dto = await _repository.GetHolidayConfAsync(ct);
        dto.Holidays.Select(h => h.Date).Should().Equal(new DateOnly(2027, 4, 30), new DateOnly(2027, 5, 4));
        dto.Holidays.Should().OnlyContain(h => h.Source == HolidaySource.Web);
    }

    [Fact]
    public async Task SaveImportedYearAsync_DateAlreadyStored_KeepsTheStoredRow()
    {
        var ct = TestContext.Current.CancellationToken;
        await SaveOverStoredAsync(
            [PublicHoliday.Create(new DateOnly(2027, 5, 3), "My Easter Monday")],
            new HolidayYearRange(2027, 2027), ct);

        await _repository.SaveImportedYearAsync(2027,
            [
                PublicHoliday.Create(new DateOnly(2027, 5, 3), "Easter Monday", HolidaySource.Web),
                PublicHoliday.Create(new DateOnly(2027, 5, 4), "Labor Day Holiday", HolidaySource.Web),
            ], ct);

        var dto = await _repository.GetHolidayConfAsync(ct);
        dto.Holidays.Should().Equal(
            new HolidayEntryDto(new DateOnly(2027, 5, 3), "My Easter Monday", HolidaySource.Manual),
            new HolidayEntryDto(new DateOnly(2027, 5, 4), "Labor Day Holiday", HolidaySource.Web));
    }

    [Fact]
    public async Task SaveImportedYearAsync_YearAlreadyImported_AddsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web)], ct);

        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 11, 11), "Armistice Day", HolidaySource.Web)], ct);

        var dto = await _repository.GetHolidayConfAsync(ct);
        dto.Holidays.Select(h => h.Date).Should().Equal(new DateOnly(2027, 4, 30));
        (await _repository.GetImportedYearsAsync(ct)).Should().BeEquivalentTo([2027]);
    }

    [Fact]
    public async Task SaveHolidaysAsync_AfterImport_KeepsTheYearImported()
    {
        var ct = TestContext.Current.CancellationToken;
        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web)], ct);

        await SaveOverStoredAsync([], new HolidayYearRange(2027, 2027), ct);

        (await _repository.GetImportedYearsAsync(ct)).Should().BeEquivalentTo([2027],
            "a page save replaces the rows the user sees, not the record of what was imported");
    }

    [Fact]
    public async Task SaveHolidaysAsync_ImportFinishedAfterPageLoaded_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        var loadedRevision = (await _repository.GetHolidayConfAsync(ct)).Revision;
        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web)], ct);

        var saved = await _repository.SaveHolidaysAsync([], new HolidayYearRange(2027, 2027), loadedRevision, ct);

        saved.Should().BeFalse("the page never saw the imported Good Friday");
    }

    [Fact]
    public async Task SaveHolidaysAsync_ImportFinishedAfterPageLoaded_KeepsTheImportedRows()
    {
        var ct = TestContext.Current.CancellationToken;
        var loadedRevision = (await _repository.GetHolidayConfAsync(ct)).Revision;
        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web)], ct);

        await _repository.SaveHolidaysAsync([], new HolidayYearRange(2028, 2028), loadedRevision, ct);

        var dto = await _repository.GetHolidayConfAsync(ct);
        dto.Holidays.Select(h => h.Date).Should().Equal(new DateOnly(2027, 4, 30));
    }

    [Fact]
    public async Task SaveHolidaysAsync_StaleRevision_KeepsTheStoredYearRange()
    {
        var ct = TestContext.Current.CancellationToken;
        await SaveOverStoredAsync([], new HolidayYearRange(2026, 2027), ct);
        var loadedRevision = (await _repository.GetHolidayConfAsync(ct)).Revision;
        await _repository.SaveImportedYearAsync(2027,
            [PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web)], ct);

        await _repository.SaveHolidaysAsync([], new HolidayYearRange(2028, 2028), loadedRevision, ct);

        var dto = await _repository.GetHolidayConfAsync(ct);
        (dto.StartYear, dto.EndYear).Should().Be((2026, 2027));
    }
}
