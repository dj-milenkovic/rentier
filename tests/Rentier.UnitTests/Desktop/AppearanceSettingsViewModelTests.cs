using Rentier.Tests.Common.Async;
using ReactiveUI.Primitives.Signals;
using System.Globalization;
using FluentAssertions;
using ReactiveUI.Primitives.Concurrency;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class AppearanceSettingsViewModelTests
{
    private static (AppearanceSettingsViewModel vm, ILocalizationService loc, ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>> handler)
        Build(
            string initialCulture = "sr-Latn",
            NumberFormatService? numberFormat = null,
            Result<VoidResult, Error>? saveResult = null)
    {
        var themeService = Substitute.For<IThemeService>();
        themeService.GetPreference().Returns(ThemePreference.System);

        var locService = Substitute.For<ILocalizationService>();
        locService.CurrentCultureCode.Returns(initialCulture);
        // Make CultureChanged observable never emit (test-only stub)
        locService.CultureChanged.Returns(Signal.Never<string>());

        var setHandler = Substitute.For<ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>>>();
        setHandler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(saveResult ?? Result<VoidResult, Error>.Success(VoidResult.Value));
        locService[Arg.Any<string>()].Returns(c => c.Arg<string>() switch
        {
            "NumberFormat_System" => "System ({0})",
            "NumberFormat_Serbian" => "Serbian ({0})",
            "NumberFormat_English" => "English ({0})",
            var key => key,
        });

        var vm = new AppearanceSettingsViewModel(
            themeService, locService, setHandler, numberFormat ?? DesktopTestDoubles.NumberFormat(), ImmediateSequencer.Instance);
        return (vm, locService, setHandler);
    }

    // ── T029: Initial SelectedLanguage matches localizationService.CurrentCultureCode ──

    [Fact]
    public void Constructor_SelectedLanguage_MatchesCurrentCultureCode()
    {
        var (vm, loc, _) = Build("sr-Latn");

        vm.SelectedLanguage.Should().Be("sr-Latn");
    }

    [Fact]
    public void Constructor_SelectedLanguage_EnglishWhenCultureIsEn()
    {
        var (vm, _, _) = Build("en");

        vm.SelectedLanguage.Should().Be("en");
    }

    // ── T029: Selecting language calls SetUserPreferenceCommand ──────────────

    [Fact]
    public async Task SelectLanguage_English_CallsSetUserPreferenceCommand()
    {
        var (vm, loc, handler) = Build("sr-Latn");

        vm.SelectedLanguage = "en";

        await WaitForSavedLanguageAsync(handler, "en");
        await handler.Received(1).HandleAsync(
            Arg.Is<SetUserPreferenceCommand>(c => c!.Key == "Language" && c.Value == "en"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SelectLanguage_SameLanguageTwice_DoesNotTriggerDuplicateCommand()
    {
        var (vm, _, handler) = Build("sr-Latn");

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "en"; // same value: must be deduplicated
        vm.SelectedLanguage = "sr-Latn";

        // Saves are made in selection order, so once the later, distinct selection is saved
        // a duplicate "en" save would already have arrived: the count below is final.
        await WaitForSavedLanguageAsync(handler, "sr-Latn");
        await handler.Received(1).HandleAsync(
            Arg.Is<SetUserPreferenceCommand>(c => c!.Value == "en"),
            Arg.Any<CancellationToken>());
    }

    private static Task WaitForSavedLanguageAsync(
        ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>> handler, string code) =>
        Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Value: var v } && v == code),
            $"the language preference '{code}' to be saved",
            cancellationToken: TestContext.Current.CancellationToken);

    // ── T033: LanguageOptions contains exactly 2 entries ─────────────────────

    [Fact]
    public void LanguageOptions_ContainsExactlyTwoEntries()
    {
        AppearanceSettingsViewModel.LanguageOptions.Should().HaveCount(2);
    }

    [Fact]
    public void LanguageOptions_ContainsEnglishEntry()
    {
        AppearanceSettingsViewModel.LanguageOptions
            .Should().Contain(opt => opt.Code == "en" && opt.DisplayName == "English");
    }

    [Fact]
    public void LanguageOptions_ContainsSrLatnEntry()
    {
        AppearanceSettingsViewModel.LanguageOptions
            .Should().Contain(opt => opt.Code == "sr-Latn" && opt.DisplayName == "Srpski");
    }

    [Fact]
    public void LanguageOptions_LabelsAreInOwnLanguage_NotLocalizerBound()
    {
        // English label must always be "English" regardless of culture
        var englishOption = AppearanceSettingsViewModel.LanguageOptions
            .First(o => o.Code == "en");
        englishOption.DisplayName.Should().Be("English");

        // Srpski label must always be "Srpski" regardless of culture
        var serbianOption = AppearanceSettingsViewModel.LanguageOptions
            .First(o => o.Code == "sr-Latn");
        serbianOption.DisplayName.Should().Be("Srpski");
    }

    // ── Number format (#262) ────────────────────────────────────────────────

    [Fact]
    public void Constructor_NumberFormatAlreadyApplied_SelectsIt()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        numberFormat.Apply(NumberFormatPreference.English);

        var (vm, _, _) = Build(numberFormat: numberFormat);

        vm.SelectedNumberFormat.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public void IsNumberFormatSerbian_SetTrue_SelectsSerbian()
    {
        var (vm, _, _) = Build();

        vm.IsNumberFormatSerbian = true;

        vm.SelectedNumberFormat.Should().Be(NumberFormatPreference.Serbian);
    }

    [Fact]
    public void SelectedNumberFormat_Serbian_UnchecksSystemRadio()
    {
        var (vm, _, _) = Build();

        vm.SelectedNumberFormat = NumberFormatPreference.Serbian;

        vm.IsNumberFormatSystem.Should().BeFalse();
    }

    [Fact]
    public async Task SelectedNumberFormat_Serbian_AppliesAndSavesSerbian()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        var (vm, _, handler) = Build(numberFormat: numberFormat);

        vm.SelectedNumberFormat = NumberFormatPreference.Serbian;

        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Key: "NumberFormat", Value: "sr" }),
            "the number format preference 'sr' to be saved",
            cancellationToken: TestContext.Current.CancellationToken);
        numberFormat.Preference.Should().Be(NumberFormatPreference.Serbian);
    }

    /// <summary>
    /// Picks Serbian, then English while the Serbian save is still running, then lets that save finish.
    /// Returns the service and the preference codes sent to the handler, in order.
    /// </summary>
    private static async Task<(NumberFormatService Service, List<string> Saved)> PickTwiceDuringPendingSaveAsync()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        var (vm, _, handler) = Build(numberFormat: numberFormat);
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        var saved = new List<string>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(Result<VoidResult, Error>.Success(VoidResult.Value)));
        handler.When(x => x.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>()))
            .Do(ci => saved.Add(ci.Arg<SetUserPreferenceCommand>().Value));

        vm.SelectedNumberFormat = NumberFormatPreference.Serbian;  // first save is now in flight
        vm.SelectedNumberFormat = NumberFormatPreference.English;  // must be queued, not dropped
        firstSave.SetResult(Result<VoidResult, Error>.Success(VoidResult.Value));

        await Eventually.UntilAsync(() => saved.Count >= 2, "both preference saves to be sent",
            cancellationToken: TestContext.Current.CancellationToken);
        return (numberFormat, saved);
    }

    [Fact]
    public async Task SelectedNumberFormat_PickedWhilePreviousSaveRuns_SavesEveryChoiceInOrder()
    {
        var (_, saved) = await PickTwiceDuringPendingSaveAsync();

        saved.Should().Equal("sr", "en");
    }

    [Fact]
    public async Task SelectedNumberFormat_PickedWhilePreviousSaveRuns_AppliesLatestChoice()
    {
        var (numberFormat, _) = await PickTwiceDuringPendingSaveAsync();

        numberFormat.Preference.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public async Task SelectedNumberFormat_PreviousSaveThrows_StillSavesNextChoice()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        var (vm, _, handler) = Build(numberFormat: numberFormat);
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<Result<VoidResult, Error>>(new InvalidOperationException("disk full")),
                _ => Task.FromResult(Result<VoidResult, Error>.Success(VoidResult.Value)));

        vm.SelectedNumberFormat = NumberFormatPreference.Serbian;
        vm.SelectedNumberFormat = NumberFormatPreference.English;

        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Value: "en" }),
            "the second choice to be saved after the first save threw",
            cancellationToken: TestContext.Current.CancellationToken);
        numberFormat.Preference.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public async Task SetNumberFormatCommand_English_AppliesEnglish()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        var (vm, _, _) = Build(numberFormat: numberFormat);

        await vm.SetNumberFormatCommand.Execute(NumberFormatPreference.English);

        numberFormat.Preference.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public async Task SetNumberFormatCommand_English_SavesEnCode()
    {
        var (vm, _, handler) = Build();

        await vm.SetNumberFormatCommand.Execute(NumberFormatPreference.English);

        await handler.Received(1).HandleAsync(
            Arg.Is<SetUserPreferenceCommand>(c => c!.Key == UserPreferenceKeys.NUMBER_FORMAT && c.Value == "en"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetNumberFormatCommand_SaveFails_ShowsSaveFailedMessage()
    {
        var (vm, _, _) = Build(saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        await vm.SetNumberFormatCommand.Execute(NumberFormatPreference.English);

        vm.NumberFormatError.Should().Be("NumberFormat_SaveFailed");
    }

    [Fact]
    public async Task SetNumberFormatCommand_SaveFails_StillApplies()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat();
        var (vm, _, _) = Build(numberFormat: numberFormat, saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        await vm.SetNumberFormatCommand.Execute(NumberFormatPreference.English);

        numberFormat.Preference.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public void NumberFormatSystemLabel_SerbianSystem_ShowsSystemExample()
    {
        var (vm, _, _) = Build(numberFormat: DesktopTestDoubles.NumberFormat("sr-Latn-RS"));

        vm.NumberFormatSystemLabel.Should().Be("System (1.234,56)");
    }

    [Fact]
    public void NumberFormatSystemLabel_EnglishApplied_StillShowsSystemExample()
    {
        var numberFormat = DesktopTestDoubles.NumberFormat("sr-Latn-RS");
        numberFormat.Apply(NumberFormatPreference.English);

        var (vm, _, _) = Build(numberFormat: numberFormat);

        vm.NumberFormatSystemLabel.Should().Be("System (1.234,56)");
    }

    [Fact]
    public void NumberFormatEnglishLabel_SerbianSystem_ShowsEnglishExample()
    {
        var (vm, _, _) = Build(numberFormat: DesktopTestDoubles.NumberFormat("sr-Latn-RS"));

        vm.NumberFormatEnglishLabel.Should().Be("English (1,234.56)");
    }
}
