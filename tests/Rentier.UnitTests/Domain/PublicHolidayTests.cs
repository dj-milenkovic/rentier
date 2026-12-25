using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

public class PublicHolidayTests
{
    [Fact]
    public void Create_ValidInputs_ReturnsEntity()
    {
        var holiday = PublicHoliday.Create(new DateOnly(2025, 1, 1), "New Year's Day");
        holiday.Id.Should().NotBe(Guid.Empty);
        holiday.Date.Year.Should().Be(2025);
        holiday.Name.Should().Be("New Year's Day");
        holiday.Year.Should().Be(2025);
    }

    [Fact]
    public void Create_WithNullName_ThrowsDomainException()
    {
        var act = () => PublicHoliday.Create(new DateOnly(2025, 1, 1), null!);

        act.Should().Throw<DomainException>().WithMessage("*name*");
    }

    [Fact]
    public void Create_WithWhitespaceName_ThrowsDomainException()
    {
        var act = () => PublicHoliday.Create(new DateOnly(2025, 1, 1), "   ");
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void YearProperty_MatchesDateYear()
    {
        var holiday = PublicHoliday.Create(new DateOnly(2026, 6, 28), "Vidovdan");
        holiday.Year.Should().Be(2026);
    }

    [Fact]
    public void Create_WithoutSource_IsManual()
    {
        var holiday = PublicHoliday.Create(new DateOnly(2027, 6, 1), "Company day off");

        holiday.Source.Should().Be(HolidaySource.Manual);
    }

    [Fact]
    public void Create_WithWebSource_KeepsSource()
    {
        var holiday = PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", HolidaySource.Web);

        holiday.Source.Should().Be(HolidaySource.Web);
    }

    [Fact]
    public void Create_WithUndefinedSource_ThrowsDomainException()
    {
        var act = () => PublicHoliday.Create(new DateOnly(2027, 4, 30), "Good Friday", (HolidaySource)7);

        act.Should().Throw<DomainException>().WithMessage("*source*");
    }

    [Fact]
    public void Create_UndefinedSourceUnderSwedishCulture_MessageUsesAsciiMinus()
    {
        using var _ = new CultureScope("sv-SE");

        var act = () => PublicHoliday.Create(new DateOnly(2024, 1, 1), "x", (HolidaySource)(-3));

        act.Should().Throw<DomainException>().Which.Message.Should().Be("Unknown holiday source '-3'.");
    }
}
