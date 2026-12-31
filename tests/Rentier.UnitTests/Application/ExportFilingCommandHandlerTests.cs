using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;

namespace Rentier.UnitTests.Application;

public class ExportFilingCommandHandlerTests
{
    private readonly IFilingRepository _filings = Substitute.For<IFilingRepository>();
    private readonly ITaxpayerProfileRepository _profiles = Substitute.For<ITaxpayerProfileRepository>();
    private readonly IXmlFilingSerializer _serializer = Substitute.For<IXmlFilingSerializer>();
    private readonly ExportFilingCommandHandler _sut;

    public ExportFilingCommandHandlerTests()
    {
        _serializer.Serialize(Arg.Any<Filing>(), Arg.Any<TaxpayerProfile>(), Arg.Any<string>())
            .Returns(Result<byte[], Error>.Success("<?"u8.ToArray()));

        _sut = new ExportFilingCommandHandler(_filings, _profiles, _serializer);
    }

    private static Filing MakeFiling(
        IncomeType incomeType = IncomeType.Dividend,
        Guid? reportId = null,
        string? ticker = null,
        string payingEntity = "ACME Corp",
        string? paymentNotes = null)
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(incomeType, payingEntity, new DateOnly(2025, 3, 15), 10000m, 1500m, 1500m, 0m),
            Guid.NewGuid(), new DateOnly(2025, 4, 30),
            new FilingProvenance(ReportId: reportId, Ticker: ticker, PaymentNotes: paymentNotes));
        return filing;
    }

    private static TaxpayerProfile MakeProfile()
        => new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Beograd 1", "018");

    [Fact]
    public async Task HandleAsync_FilingNotFound_ReturnsFailure()
    {
        var id = Guid.NewGuid();
        _filings.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns((Filing?)null);

        var result = await _sut.HandleAsync(new ExportFilingCommand(id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task HandleAsync_ProfileNotFound_ReturnsFailure()
    {
        var filing = MakeFiling();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns((TaxpayerProfile?)null);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DOMAIN_ERROR");
        result.Error.Message.Should().Contain("profile");
    }

    [Fact]
    public async Task HandleAsync_NullReportIdWithoutPaymentNotes_UsesDefaultManualPaymentNotes()
    {
        var filing = MakeFiling(reportId: null);
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        _serializer.Received(1).Serialize(filing, profile, "Isplata na brokerski račun");
    }

    [Fact]
    public async Task HandleAsync_NullReportIdWithFilingPaymentNotes_UsesFilingPaymentNotes()
    {
        var filing = MakeFiling(reportId: null, paymentNotes: "Isplata na brokerski racun");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        _serializer.Received(1).Serialize(filing, profile, "Isplata na brokerski racun");
    }

    [Fact]
    public async Task HandleAsync_ReportBackedFiling_UsesItsOwnSnapshotNotes()
    {
        var filing = MakeFiling(reportId: Guid.NewGuid(), paymentNotes: "Notes when filed");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        _serializer.Received(1).Serialize(filing, profile, "Notes when filed");
    }

    [Fact]
    public async Task HandleAsync_ReportBackedFilingWithoutNotes_UsesDefaultPaymentNotes()
    {
        var filing = MakeFiling(reportId: Guid.NewGuid());
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        _serializer.Received(1).Serialize(filing, profile, "Isplata na brokerski račun");
    }

    [Fact]
    public async Task HandleAsync_ManualFilingWithWhitespaceNotes_UsesDefaultPaymentNotes()
    {
        var filing = MakeFiling(reportId: null, paymentNotes: "   ");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        _serializer.Received(1).Serialize(filing, profile, "Isplata na brokerski račun");
    }

    [Fact]
    public async Task HandleAsync_FilingWithTicker_UsesTickerInFilename()
    {
        var filing = MakeFiling(ticker: "BABA");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SuggestedFileName.Should().Be("2025-03-BABA.xml");
    }

    [Fact]
    public async Task HandleAsync_NullTickerWithPayingEntity_UsesPayingEntityInFilename()
    {
        var filing = MakeFiling(ticker: null, payingEntity: "ACME Corp");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SuggestedFileName.Should().Be("2025-03-ACME_Corp.xml");
    }

    [Fact]
    public async Task HandleAsync_TickerWithUnsafeChars_SanitizesFilename()
    {
        var filing = MakeFiling(ticker: "BAD:NAME*");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SuggestedFileName.Should().Be("2025-03-BAD_NAME_.xml");
    }

    [Fact]
    public async Task HandleAsync_DividendFiling_ReturnsDividendResult()
    {
        var filing = MakeFiling(IncomeType.Dividend, ticker: "ACME");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SuggestedFileName.Should().Be("2025-03-ACME.xml");
        result.Value.Bytes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task HandleAsync_InterestFiling_ReturnsInterestResult()
    {
        var filing = MakeFiling(IncomeType.Interest, ticker: "AAPL");
        var profile = MakeProfile();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(profile);

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SuggestedFileName.Should().Be("2025-03-AAPL.xml");
        result.Value.Bytes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task HandleAsync_SerializerReturnsFailure_ReturnsSameErrorCode()
    {
        var filing = MakeFiling();
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(MakeProfile());
        _serializer.Serialize(Arg.Any<Filing>(), Arg.Any<TaxpayerProfile>(), Arg.Any<string>())
            .Returns(Result<byte[], Error>.Failure(
                new Error(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME, "invalid character")));

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME);
    }

    [Theory]
    [InlineData("th-TH")] // Buddhist calendar: year 2568
    [InlineData("ar-SA")] // Umm al-Qura calendar: year and month differ
    public async Task HandleAsync_NonGregorianOsCulture_FileNameUsesGregorianYearMonth(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(ticker: "AAPL");
        _filings.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        _profiles.GetAsync(Arg.Any<CancellationToken>()).Returns(MakeProfile());

        var result = await _sut.HandleAsync(new ExportFilingCommand(filing.Id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be("2025-03-AAPL.xml");
    }
}

