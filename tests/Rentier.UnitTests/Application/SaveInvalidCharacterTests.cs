using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Filings;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests.Application;

/// <summary>Issue #334: free text that a PP-OPO XML file cannot hold is refused when it is saved.</summary>
public sealed class SaveInvalidCharacterTests
{
    private const string BAD = "Petar\u000BPetrović";
    private const string VALID = "ČĆŽŠĐ čćžšđ\tline\nbreak";

    private readonly ITaxpayerProfileRepository _profiles = Substitute.For<ITaxpayerProfileRepository>();
    private readonly IImporterRepository _importers = Substitute.For<IImporterRepository>();
    private readonly IFilingRepository _filings = Substitute.For<IFilingRepository>();
    private readonly IExchangeRateResolver _rates = Substitute.For<IExchangeRateResolver>();
    private readonly IHolidayCalendarProvider _holidays = Substitute.For<IHolidayCalendarProvider>();

    private Task<Result<VoidResult, Error>> SaveProfileAsync(
        string fullName = "Name", string address = "Address", string? phone = null, string? email = null) =>
        new SaveTaxpayerProfileCommandHandler(_profiles, NullLogger<SaveTaxpayerProfileCommandHandler>.Instance)
            .HandleAsync(
                new SaveTaxpayerProfileCommand("1234567890123", fullName, address, "049", phone, email),
                TestContext.Current.CancellationToken);

    private Task<Result<Guid, Error>> AddImporterAsync(string notes) =>
        new AddImporterCommandHandler(_importers, NullLogger<AddImporterCommandHandler>.Instance)
            .HandleAsync(
                new AddImporterCommand("Importer", ReportType.IbkrCsv, null, null, "", "", "", notes, ""),
                TestContext.Current.CancellationToken);

    private Task<Result<VoidResult, Error>> UpdateImporterAsync(string notes)
    {
        var existing = Importer.Create("Importer", ReportType.IbkrCsv);
        _importers.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);
        return new UpdateImporterCommandHandler(_importers, NullLogger<UpdateImporterCommandHandler>.Instance)
            .HandleAsync(
                new UpdateImporterCommand(existing.Id, "Importer", ReportType.IbkrCsv, null, null, "", "", "", notes, ""),
                TestContext.Current.CancellationToken);
    }

    private Task<Result<Guid, Error>> CreateManualAsync(string notes) =>
        new CreateManualFilingCommandHandler(_rates, _holidays, _filings, TestClock.Provider())
            .HandleAsync(
                new CreateManualFilingCommand(
                    Guid.NewGuid(), IncomeType.Dividend, "AAPL", new DateOnly(2024, 1, 15), "USD", 24.00m, 21.60m, notes),
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task HandleAsync_FullNameWithControlCharacter_ReturnsFullNameError()
    {
        var result = await SaveProfileAsync(fullName: BAD);

        result.Error.Code.Should().Be(ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME);
    }

    [Fact]
    public async Task HandleAsync_AddressWithControlCharacter_ReturnsAddressError()
    {
        var result = await SaveProfileAsync(address: BAD);

        result.Error.Code.Should().Be(ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_ADDRESS);
    }

    [Fact]
    public async Task HandleAsync_PhoneNumberWithControlCharacter_ReturnsPhoneNumberError()
    {
        var result = await SaveProfileAsync(phone: BAD);

        result.Error.Code.Should().Be(ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER);
    }

    [Fact]
    public async Task HandleAsync_EmailWithControlCharacter_ReturnsEmailError()
    {
        var result = await SaveProfileAsync(email: BAD);

        result.Error.Code.Should().Be(ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_EMAIL);
    }

    [Fact]
    public async Task HandleAsync_InvalidCharacter_MessageNamesPositionButNotTheText()
    {
        var result = await SaveProfileAsync(fullName: BAD);

        result.Error.Message.Should().Contain("U+000B").And.Contain("position 6").And.NotContain("Petar");
    }

    [Fact]
    public async Task HandleAsync_AddImporterNotesWithControlCharacter_ReturnsPaymentNotesError()
    {
        var result = await AddImporterAsync(BAD);

        result.Error.Code.Should().Be(ErrorCodes.IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
    }

    [Fact]
    public async Task HandleAsync_UpdateImporterNotesWithControlCharacter_ReturnsPaymentNotesError()
    {
        var result = await UpdateImporterAsync(BAD);

        result.Error.Code.Should().Be(ErrorCodes.IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
    }

    [Fact]
    public async Task HandleAsync_ManualNotesWithControlCharacter_ReturnsPaymentNotesError()
    {
        var result = await CreateManualAsync(BAD);

        result.Error.Code.Should().Be(ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
    }

    [Fact]
    public async Task HandleAsync_InvalidCharacter_DoesNotSave()
    {
        await SaveProfileAsync(fullName: BAD);
        await AddImporterAsync(BAD);
        await UpdateImporterAsync(BAD);
        await CreateManualAsync(BAD);

        _profiles.ReceivedCalls().Should().BeEmpty();
        await _importers.DidNotReceive().AddAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
        await _importers.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
        _filings.ReceivedCalls().Should().BeEmpty();
        _holidays.ReceivedCalls().Should().BeEmpty();
        _rates.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_SerbianLettersTabAndLineBreak_Saves()
    {
        var profile = await SaveProfileAsync(VALID, VALID, VALID, VALID);
        var added = await AddImporterAsync(VALID);
        var updated = await UpdateImporterAsync(VALID);

        new[] { profile.IsSuccess, added.IsSuccess, updated.IsSuccess }.Should().AllBeEquivalentTo(true);
    }
}
