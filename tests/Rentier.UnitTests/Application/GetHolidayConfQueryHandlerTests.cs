using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.DTOs;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

public class GetHolidayConfQueryHandlerTests
{
    private readonly IHolidayRepository _repo = Substitute.For<IHolidayRepository>();
    private readonly GetHolidayConfQueryHandler _handler;

    public GetHolidayConfQueryHandlerTests()
    {
        _handler = new GetHolidayConfQueryHandler(_repo, TestClock.Provider(), NullLogger<GetHolidayConfQueryHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_NoYearRangeSaved_DefaultsToCurrentAndNextYear()
    {
        var currentYear = TestClock.TODAY.Year;
        _repo.GetHolidayConfAsync(Arg.Any<CancellationToken>()).Returns(new HolidayConfDto(
            [new(new DateOnly(currentYear, 1, 1), "Nova godina")], 0, 0));

        var result = await _handler.HandleAsync(new GetHolidayConfQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.StartYear.Should().Be(currentYear);
        result.Value.EndYear.Should().Be(currentYear + 1);
        result.Value.Holidays.Should().HaveCount(1);
        await _repo.DidNotReceive().SaveHolidaysAsync(
            Arg.Any<IReadOnlyList<PublicHoliday>>(),
            Arg.Any<HolidayYearRange>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_SavedYearRange_ReturnsItUnchanged()
    {
        var existingDto = new HolidayConfDto(
            [
                new(new DateOnly(2025, 1, 1), "Nova godina"),
                new(new DateOnly(2025, 1, 7), "Božić"),
            ],
            2025, 2028);
        _repo.GetHolidayConfAsync(Arg.Any<CancellationToken>()).Returns(existingDto);

        var result = await _handler.HandleAsync(new GetHolidayConfQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(existingDto);
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsInfrastructureFailure()
    {
        _repo.GetHolidayConfAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));

        var result = await _handler.HandleAsync(new GetHolidayConfQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.INFRASTRUCTURE_ERROR);
        result.Error.Message.Should().Be("Database is locked");
    }
}
