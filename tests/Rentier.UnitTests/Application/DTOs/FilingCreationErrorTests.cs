using System.Globalization;
using FluentAssertions;
using Rentier.Application.DTOs;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests.Application.DTOs;

public class FilingCreationErrorTests
{
    [Fact]
    public void ToLogMessage_ThaiCulture_QuotesGregorianIsoDate()
    {
        using var _ = new CultureScope("th-TH");
        var error = new FilingCreationError("AAPL", new DateOnly(2024, 1, 15), "USD", 1234.56m, "RATE_NOT_FOUND", "No rate");

        error.ToLogMessage().Should().Be("AAPL 2024-01-15: RATE_NOT_FOUND - No rate");
    }

    [Fact]
    public void ToLogMessage_StatementRowUnderCustomNegativeSign_FormatsRowNumberInvariantly()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "~";
        using var _ = new CultureScope(culture);
        var error = new FilingCreationError(string.Empty, default, string.Empty, 0m, "ROW_INVALID", "Bad row", RowNumber: -3);

        error.ToLogMessage().Should().Be("Statement row -3: ROW_INVALID - Bad row");
    }
}
