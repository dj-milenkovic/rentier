using FluentAssertions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application.Services;

/// <summary>
/// Issue #197: holidays come from the web import. A year a calculation needs is imported on
/// demand, and a calculation never runs while a needed year is missing.
/// </summary>
public class HolidayCalendarProviderTests
{
    private readonly IHolidayRepository _repository = Substitute.For<IHolidayRepository>();
    private readonly FakeHolidayImporter _importer = new();
    private readonly HolidayCalendarProvider _sut;

    public HolidayCalendarProviderTests()
    {
        _repository.GetImportedYearsAsync(Arg.Any<CancellationToken>()).Returns(new HashSet<int>());
        _repository.GetHolidayConfAsync(Arg.Any<CancellationToken>()).Returns(new HolidayConfDto([], 0, 0));
        _sut = new HolidayCalendarProvider(_repository, _importer);
    }

    private void ArrangeImported(params int[] years)
        => _repository.GetImportedYearsAsync(Arg.Any<CancellationToken>()).Returns(years.ToHashSet());

    [Fact]
    public async Task EnsureYearsImportedAsync_AllYearsImported_DoesNotCallTheWeb()
    {
        ArrangeImported(2026, 2027);

        var result = await _sut.EnsureYearsImportedAsync([2026, 2027], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        _importer.RequestedYears.Should().BeEmpty();
        await _repository.DidNotReceive().SaveImportedYearAsync(
            Arg.Any<int>(), Arg.Any<IReadOnlyList<PublicHoliday>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EnsureYearsImportedAsync_MissingYear_ImportsAndStoresItAsWebRows()
    {
        ArrangeImported(2026);
        _importer.Returns(2027,
            new HolidayEntryDto(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2027, 5, 4), "Labor Day Holiday", HolidaySource.Web));

        var result = await _sut.EnsureYearsImportedAsync([2026, 2027], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        _importer.RequestedYears.Should().Equal(2027);
        await _repository.Received(1).SaveImportedYearAsync(
            2027,
            Arg.Is<IReadOnlyList<PublicHoliday>>(h =>
                h.Count == 2 && h.All(x => x.Source == HolidaySource.Web) &&
                h[0].Date == new DateOnly(2027, 4, 30) && h[1].Date == new DateOnly(2027, 5, 4)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EnsureYearsImportedAsync_ImporterReturnsAnotherYearsDate_StoresOnlyTheRequestedYear()
    {
        _importer.Returns(2027,
            new HolidayEntryDto(new DateOnly(2027, 1, 1), "Western New Year's Day", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2028, 1, 1), "Western New Year's Day", HolidaySource.Web));

        await _sut.EnsureYearsImportedAsync([2027], TestContext.Current.CancellationToken);

        await _repository.Received(1).SaveImportedYearAsync(
            2027,
            Arg.Is<IReadOnlyList<PublicHoliday>>(h => h.Count == 1 && h[0].Date == new DateOnly(2027, 1, 1)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EnsureYearsImportedAsync_ImportFails_ReturnsHolidaysUnavailableNamingTheYear()
    {
        _importer.Fails(2027);

        var result = await _sut.EnsureYearsImportedAsync([2027], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.HOLIDAYS_UNAVAILABLE);
        result.Error.Message.Should().Contain("2027");
        await _repository.DidNotReceive().SaveImportedYearAsync(
            Arg.Any<int>(), Arg.Any<IReadOnlyList<PublicHoliday>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EnsureYearsImportedAsync_OneOfTwoYearsFails_KeepsTheOtherImportedAndFails()
    {
        _importer.Fails(2028);

        var result = await _sut.EnsureYearsImportedAsync([2027, 2028], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Message.Should().Contain("2028").And.NotContain("2027,");
        await _repository.Received(1).SaveImportedYearAsync(
            2027, Arg.Any<IReadOnlyList<PublicHoliday>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetCalendarForAsync_EarlyJanuaryDate_ImportsThePreviousYearToo()
    {
        await _sut.GetCalendarForAsync([new DateOnly(2027, 1, 4)], TestContext.Current.CancellationToken);

        _importer.RequestedYears.Should().Equal(2026, 2027);
    }

    [Fact]
    public async Task GetCalendarForAsync_YearsImported_ReturnsTheStoredCalendar()
    {
        ArrangeImported(2027);
        _repository.GetHolidayConfAsync(Arg.Any<CancellationToken>()).Returns(new HolidayConfDto(
            [new HolidayEntryDto(new DateOnly(2027, 5, 4), "Labor Day Holiday", HolidaySource.Web)], 2027, 2027));

        var result = await _sut.GetCalendarForAsync([new DateOnly(2027, 6, 1)], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.ContainsHoliday(new DateOnly(2027, 5, 4)).Should().BeTrue();
    }

    [Fact]
    public async Task GetCalendarForAsync_ImportFails_ReturnsFailureInsteadOfACalendar()
    {
        _importer.Fails(2027);

        var result = await _sut.GetCalendarForAsync([new DateOnly(2027, 6, 1)], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.HOLIDAYS_UNAVAILABLE);
        await _repository.DidNotReceive().GetHolidayConfAsync(Arg.Any<CancellationToken>());
    }
}
