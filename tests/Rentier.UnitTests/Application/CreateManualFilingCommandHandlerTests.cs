using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Filings;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests.Application;

public class CreateManualFilingCommandHandlerTests
{
    private static readonly Guid ProfileId = Guid.NewGuid();
    private static readonly DateOnly TestDate = new(2024, 6, 17);

    private static ExchangeRateResolver MakeResolver(IExchangeRateFetcher? fetcher = null)
    {
        if (fetcher == null)
        {
            var f = Substitute.For<IExchangeRateFetcher>();
            f.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(TestDate, "USD", 108.50m)));
            fetcher = f;
        }
        return new ExchangeRateResolver(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance);
    }

    // 100.00 USD at 108.50 (MakeResolver's default) = 10,850.00 RSD gross.
    private const decimal VALID_COMMAND_GROSS_RSD = 10850.00m;

    /// <summary>ValidCommand withholds 100.00 - 85.00 = 15 USD, at 108.50 = 1,627.50 RSD.</summary>
    private const decimal VALID_COMMAND_WHT_RSD = 1627.50m;

    /// <param name="existingGrossRsd">When set, a filing for the same income event already exists with this gross.</param>
    /// <param name="existingWhtRsd">The withholding of that existing filing.</param>
    private static IFilingRepository MakeFilingRepo(
        decimal? existingGrossRsd = null, decimal existingWhtRsd = VALID_COMMAND_WHT_RSD)
    {
        var repo = Substitute.For<IFilingRepository>();
        IReadOnlyList<Filing> existing = existingGrossRsd is { } gross
            ? [ExistingFiling(gross, existingWhtRsd)]
            : [];
        repo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(), Arg.Any<CancellationToken>())
            .Returns(existing);
        return repo;
    }

    private static Filing ExistingFiling(decimal grossRsd, decimal whtRsd)
    {
        var grossTax = Math.Round(grossRsd * 0.15m, 2, MidpointRounding.AwayFromZero);
        var taxPayable = Math.Max(grossTax - whtRsd, 0m);
        return Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "AAPL", TestDate, grossRsd, whtRsd, grossTax, taxPayable),
            ProfileId, TestDate.AddDays(30), new FilingProvenance(Ticker: "AAPL"));
    }

    private static CreateManualFilingCommandHandler MakeHandler(
        IExchangeRateFetcher? fetcher = null,
        IHolidayCalendarProvider? holidayCalendar = null,
        IFilingRepository? filingRepo = null)
    {
        return new CreateManualFilingCommandHandler(MakeResolver(fetcher), holidayCalendar ?? new FakeHolidayCalendarProvider(), filingRepo ?? MakeFilingRepo(), TestClock.Provider());
    }

    private static CreateManualFilingCommand ValidCommand(decimal? netReceived = 85.00m)
        => new(ProfileId, IncomeType.Dividend, "AAPL", TestDate, "USD", 100.00m, netReceived);

    [Fact]
    public async Task HandleAsync_ValidCommandWithWht_ReturnsSuccessWithFilingId()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand(netReceived: 85.00m);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task HandleAsync_ValidCommandWithWht_CallsAddAsyncOnce()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand(netReceived: 85.00m);

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ValidCommandWithWht_TickerIsUppercasedInFiling()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "aapl", TestDate, "USD", 100.00m, 85.00m);

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.Ticker == "AAPL"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ValidCommandWithWht_FilingHasReportIdNull()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand(netReceived: 85.00m);

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.ReportId == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ValidCommandWithWht_FilingStatusIsInit()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand(netReceived: 85.00m);

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.Status == FilingStatus.Init),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithPaymentNotes_FilingHasPaymentNotes()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = new CreateManualFilingCommand(
            ProfileId, IncomeType.Dividend, "AAPL", TestDate, "USD", 100.00m, 85.00m,
            PaymentNotes: "Isplata na brokerski racun");

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.PaymentNotes == "Isplata na brokerski racun"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithoutPaymentNotes_FilingPaymentNotesIsNull()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand();

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.PaymentNotes == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NoWht_FilingWhtPaidRsdIsZero()
    {
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand(netReceived: null);

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f!.WhtPaidRsd == 0m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NoWht_ReturnsSuccess()
    {
        var handler = MakeHandler(filingRepo: MakeFilingRepo());
        var cmd = ValidCommand(netReceived: null);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_DuplicateFiling_ReturnsDuplicateFilingError()
    {
        var filingRepo = MakeFilingRepo(existingGrossRsd: VALID_COMMAND_GROSS_RSD);
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand();

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("FILING_CREATE_DUPLICATE");
    }

    [Fact]
    public async Task HandleAsync_DuplicateFiling_AddAsyncNotCalled()
    {
        var filingRepo = MakeFilingRepo(existingGrossRsd: VALID_COMMAND_GROSS_RSD);
        var handler = MakeHandler(filingRepo: filingRepo);
        var cmd = ValidCommand();

        await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        await filingRepo.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ExistingFilingSameGrossDifferentWithholding_ReturnsCorrectionDetectedError()
    {
        var handler = MakeHandler(filingRepo: MakeFilingRepo(VALID_COMMAND_GROSS_RSD, existingWhtRsd: 0m));

        var result = await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
    }

    [Fact]
    public async Task HandleAsync_ExistingFilingSameGrossDifferentWithholding_AddAsyncNotCalled()
    {
        var filingRepo = MakeFilingRepo(VALID_COMMAND_GROSS_RSD, existingWhtRsd: 0m);
        var handler = MakeHandler(filingRepo: filingRepo);

        await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        await filingRepo.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ExistingFilingWithDifferentGross_ReturnsCorrectionDetectedError()
    {
        var handler = MakeHandler(filingRepo: MakeFilingRepo(existingGrossRsd: 9000m));

        var result = await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
    }

    [Fact]
    public async Task HandleAsync_ExistingFilingWithDifferentGross_AddAsyncNotCalled()
    {
        var filingRepo = MakeFilingRepo(existingGrossRsd: 9000m);
        var handler = MakeHandler(filingRepo: filingRepo);

        await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        await filingRepo.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_BlankTicker_ReturnsTickerRequiredError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, " ", TestDate, "USD", 100m, null);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("TICKER_REQUIRED");
    }

    [Fact]
    public async Task HandleAsync_GrossAmountZero_ReturnsGrossRequiredError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "AAPL", TestDate, "USD", 0m, null);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("GROSS_REQUIRED");
    }

    [Fact]
    public async Task HandleAsync_NetExceedsGross_ReturnsNetExceedsGrossError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "AAPL", TestDate, "USD", 100m, 200m);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("NET_EXCEEDS_GROSS");
    }

    [Fact]
    public async Task HandleAsync_DefaultIncomeDate_ReturnsDateRequiredError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "AAPL", default, "USD", 100m, null);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DATE_REQUIRED");
    }

    [Fact]
    public async Task HandleAsync_FutureIncomeDate_ReturnsDateInFutureError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "AAPL", TestClock.TODAY.AddDays(1), "USD", 100m, null);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.DATE_IN_FUTURE);
    }

    [Fact]
    public async Task HandleAsync_NegativeNetReceived_ReturnsNetNegativeError()
    {
        var handler = MakeHandler();
        var cmd = new CreateManualFilingCommand(ProfileId, IncomeType.Dividend, "AAPL", TestDate, "USD", 100m, -1m);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("NET_NEGATIVE");
    }



    [Fact]
    public async Task HandleAsync_NbsUnreachable_ReturnsRateSourceUnavailableError()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.NBS_HTTP_ERROR, "network down")));

        var handler = MakeHandler(fetcher: fetcher);
        var cmd = ValidCommand();

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task HandleAsync_ValidCommand_AsksCalendarForTheIncomeDate()
    {
        var calendar = new FakeHolidayCalendarProvider();
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(holidayCalendar: calendar, filingRepo: filingRepo);

        await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        calendar.RequestedDates.Should().Equal(TestDate);
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailable_FailsWithoutCalculating()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        var filingRepo = MakeFilingRepo();
        var handler = MakeHandler(fetcher: fetcher, holidayCalendar: FakeHolidayCalendarProvider.Failing(), filingRepo: filingRepo);

        var result = await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.HOLIDAYS_UNAVAILABLE);
        await fetcher.DidNotReceive().FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await filingRepo.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("sr-Latn-RS")]
    public async Task HandleAsync_CorrectionDetectedUnderNonInvariantCulture_MessageUsesIsoDateAndInvariantAmounts(string culture)
    {
        using var _ = new CultureScope(culture);
        var handler = MakeHandler(filingRepo: MakeFilingRepo(existingGrossRsd: 1234.56m, existingWhtRsd: 0m));

        var result = await handler.HandleAsync(ValidCommand(), TestContext.Current.CancellationToken);

        result.Error.Message.Should().Be(
            "A filing for 'AAPL' on 2024-06-17 already exists with gross 1234.56 RSD and withholding 0.00 RSD (this entry: gross 10850.00 RSD, withholding 1627.50 RSD). Edit or delete that filing instead of adding a second one.");
    }
}
