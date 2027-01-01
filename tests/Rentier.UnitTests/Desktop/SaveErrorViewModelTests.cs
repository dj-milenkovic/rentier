using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>Issue #334: the pages show a localised message naming the refused field and keep the typed text.</summary>
public sealed class SaveErrorViewModelTests
{
    private const string BAD = "Petar\u000BPetrović";

    private static ILocalizationService Localization(string culture)
    {
        var localization = new LocalizationService();
        localization.SetCulture(culture);
        return localization;
    }

    private static IQueryHandler<TQuery, Result<TValue, Error>> Query<TQuery, TValue>(TValue value)
    {
        var handler = Substitute.For<IQueryHandler<TQuery, Result<TValue, Error>>>();
        handler.HandleAsync(Arg.Any<TQuery>(), Arg.Any<CancellationToken>()).Returns(Result<TValue, Error>.Success(value));
        return handler;
    }

    private static ICommandHandler<TCommand, Result<TValue, Error>> Command<TCommand, TValue>(Result<TValue, Error> answer)
    {
        var handler = Substitute.For<ICommandHandler<TCommand, Result<TValue, Error>>>();
        handler.HandleAsync(Arg.Any<TCommand>(), Arg.Any<CancellationToken>()).Returns(answer);
        return handler;
    }

    private static Result<TValue, Error> Refused<TValue>(string code) =>
        Result<TValue, Error>.Failure(new Error(code, "English detail"));

    private static ProfileSettingsViewModel ProfileVm(
        ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>> save,
        TaxpayerProfileDto? stored = null,
        string culture = "en") =>
        new(save, Query<GetTaxpayerProfileQuery, TaxpayerProfileDto?>(stored), Localization(culture))
        {
            Jmbg = "1234567890123",
            FullName = BAD,
            Address = "Address",
            OpstinaCode = "049",
        };

    [Theory]
    [InlineData("en", ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME, nameof(Strings.Save_Error_InvalidCharacter_FullName))]
    [InlineData("sr-Latn", ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME, nameof(Strings.Save_Error_InvalidCharacter_FullName))]
    [InlineData("en", ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_ADDRESS, nameof(Strings.Save_Error_InvalidCharacter_Address))]
    [InlineData("sr-Latn", ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER, nameof(Strings.Save_Error_InvalidCharacter_PhoneNumber))]
    [InlineData("en", ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_EMAIL, nameof(Strings.Save_Error_InvalidCharacter_Email))]
    public async Task SaveCommand_InvalidCharacter_ShowsLocalizedFieldMessage(string culture, string code, string key)
    {
        var vm = ProfileVm(
            Command<SaveTaxpayerProfileCommand, VoidResult>(Refused<VoidResult>(code)), culture: culture);

        await vm.SaveCommand.RunAsync();

        vm.ErrorMessage.Should().Be(Localization(culture)[key]).And.NotStartWith("[");
    }

    [Fact]
    public async Task SaveCommand_InvalidCharacter_KeepsTypedText()
    {
        var vm = ProfileVm(Command<SaveTaxpayerProfileCommand, VoidResult>(
            Refused<VoidResult>(ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME)));

        await vm.SaveCommand.RunAsync();

        vm.FullName.Should().Be(BAD);
    }

    [Fact]
    public async Task LoadedStoredInvalidText_CanBeCorrectedAndSaved()
    {
        var save = Command<SaveTaxpayerProfileCommand, VoidResult>(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = ProfileVm(save, new TaxpayerProfileDto(Guid.NewGuid(), "1234567890123", BAD, "Address", "049", null, null));
        await vm.LoadAsync(TestContext.Current.CancellationToken);
        var loaded = vm.FullName;

        vm.FullName = "Petar Petrović";
        await vm.SaveCommand.RunAsync();

        loaded.Should().Be(BAD);
        vm.ErrorMessage.Should().BeNull();
        await save.Received(1).HandleAsync(
            Arg.Is<SaveTaxpayerProfileCommand>(c => c!.FullName == "Petar Petrović"), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("sr-Latn")]
    public async Task ImporterSaveCommand_InvalidCharacter_ShowsLocalizedNotesMessageAndKeepsText(string culture)
    {
        var vm = new ImporterSettingsViewModel(
            new ImporterSettingsHandlers(
                Query<GetImportersQuery, IReadOnlyList<ImporterDto>>([]),
                Query<GetTaxpayerProfileQuery, TaxpayerProfileDto?>(null),
                Query<GetMailboxesQuery, IReadOnlyList<MailboxDto>>([]),
                Command<AddImporterCommand, Guid>(Refused<Guid>(ErrorCodes.IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES)),
                Substitute.For<ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>>()),
            DesktopTestDoubles.Confirmation(true),
            ImmediateSequencer.Instance,
            Localization(culture))
        {
            DisplayName = "Importer",
            PaymentNotes = BAD,
        };

        await vm.SaveCommand.RunAsync();

        vm.ErrorMessage.Should().Be(Localization(culture)[nameof(Strings.Save_Error_InvalidCharacter_PaymentNotes)]);
        vm.PaymentNotes.Should().Be(BAD);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("sr-Latn")]
    public async Task ManualSaveCommand_InvalidCharacter_ShowsLocalizedNotesMessageAndKeepsText(string culture)
    {
        var preview = new ManualFilingPreviewDto(
            2821.04m, 282.10m, 423.16m, 141.06m, new DateOnly(2024, 2, 14), 117.5432m,
            new DateOnly(2024, 1, 15), ExchangeRateSourceType.Exact);
        var vm = new ManualFilingViewModel(
            new ManualFilingHandlers(
                Command<CalculateManualFilingCommand, ManualFilingPreviewDto>(
                    Result<ManualFilingPreviewDto, Error>.Success(preview)),
                Command<CreateManualFilingCommand, Guid>(Refused<Guid>(ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES)),
                Query<GetTaxpayerProfileQuery, TaxpayerProfileDto?>(
                    new TaxpayerProfileDto(Guid.NewGuid(), "1234567890123", "User", "Address", "049", null, null))),
            new ManualFilingServices(
                DesktopTestDoubles.Confirmation(),
                Substitute.For<INavigationService>(),
                NullLogger<ManualFilingViewModel>.Instance),
            ImmediateSequencer.Instance,
            Localization(culture),
            culture: CultureInfo.GetCultureInfo("en-US"));
        vm.ActivateAndLoadProfile();
        vm.Ticker = "AAPL";
        vm.IncomeDate = new DateTimeOffset(new DateTime(2024, 1, 15), TimeSpan.Zero);
        vm.GrossAmountText = "24.00";
        vm.PaymentNotesText = BAD;
        await vm.CalculateCommand.RunAsync();

        await vm.SaveCommand.RunAsync();

        vm.ErrorMessage.Should().Be(Localization(culture)[nameof(Strings.Save_Error_InvalidCharacter_PaymentNotes)]);
        vm.PaymentNotesText.Should().Be(BAD);
    }
}
