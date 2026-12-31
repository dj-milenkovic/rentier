using FluentAssertions;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Xunit;

namespace Rentier.UnitTests;

public class RateLookbackTests
{
    [Fact]
    public void EarlierDays_FromMonday_FirstIsSunday()
    {
        var monday = new DateOnly(2024, 5, 6);

        RateLookback.EarlierDays(monday).First().Should().Be(new DateOnly(2024, 5, 5));
    }

    [Fact]
    public void EarlierDays_DefaultWindow_YieldsTenDaysNewestFirst()
    {
        var expected = Enumerable.Range(1, 10).Select(i => new DateOnly(2024, 5, 6).AddDays(-i));

        RateLookback.EarlierDays(new DateOnly(2024, 5, 6)).Should().Equal(expected);
        RateLookback.EarlierDays(new DateOnly(2024, 5, 6)).Last().Should().Be(new DateOnly(2024, 4, 26));
    }

    [Fact]
    public void EarlierDays_MaxLookbackOne_YieldsOnlyPreviousDay()
    {
        RateLookback.EarlierDays(new DateOnly(2024, 5, 6), 1)
            .Should().Equal(new DateOnly(2024, 5, 5));
    }

    [Fact]
    public void EarlierDays_MaxLookbackZero_ThrowsDomainException()
    {
        var act = () => RateLookback.EarlierDays(new DateOnly(2024, 5, 6), 0);

        act.Should().Throw<DomainException>().WithMessage("*maxLookbackDays*");
    }

    [Fact]
    public void EarlierDays_AcrossYearBoundary_IncludesDec31()
    {
        RateLookback.EarlierDays(new DateOnly(2025, 1, 2), 3)
            .Should().Equal(new DateOnly(2025, 1, 1), new DateOnly(2024, 12, 31), new DateOnly(2024, 12, 30));
    }
}
