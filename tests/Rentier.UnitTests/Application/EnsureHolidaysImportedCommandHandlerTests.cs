using FluentAssertions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

public class EnsureHolidaysImportedCommandHandlerTests
{
    [Fact]
    public async Task HandleAsync_AnyDay_ImportsCurrentAndNextYear()
    {
        var calendar = new FakeHolidayCalendarProvider();
        var sut = new EnsureHolidaysImportedCommandHandler(calendar, TestClock.Provider());

        var result = await sut.HandleAsync(new EnsureHolidaysImportedCommand(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        calendar.RequestedYears.Should().Equal(TestClock.TODAY.Year, TestClock.TODAY.Year + 1);
    }

    [Fact]
    public async Task HandleAsync_ImportFails_ReturnsTheFailure()
    {
        var sut = new EnsureHolidaysImportedCommandHandler(FakeHolidayCalendarProvider.Failing(), TestClock.Provider());

        var result = await sut.HandleAsync(new EnsureHolidaysImportedCommand(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.HOLIDAYS_UNAVAILABLE);
    }
}
