using Rentier.Tests.Common.Async;
using ReactiveUI.Primitives.Signals;
using System.Globalization;
using FluentAssertions;
using ReactiveUI.Primitives.Concurrency;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class AppearanceSettingsViewModelTests
{
    private static (AppearanceSettingsViewModel vm, ILocalizationService loc, ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>> handler)
        Build(
            string initialCulture = "sr-Latn",
            RegionFormatService? regionFormat = null,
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
            nameof(Strings.RegionFormat_System) => Strings.RegionFormat_System,
            nameof(Strings.RegionFormat_Serbian) => Strings.RegionFormat_Serbian,
            nameof(Strings.RegionFormat_English) => Strings.RegionFormat_English,
            var key => key,
        });

        var vm = new AppearanceSettingsViewModel(
            themeService, locService, setHandler, regionFormat ?? DesktopTestDoubles.RegionFormat(), ImmediateSequencer.Instance);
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

    // ── Region format (#262, #269) ────────────────────────────────────────────────

    [Fact]
    public void Constructor_RegionFormatAlreadyApplied_SelectsIt()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        regionFormat.Apply(RegionFormatPreference.English);

        var (vm, _, _) = Build(regionFormat: regionFormat);

        vm.SelectedRegionFormat.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public void IsRegionFormatSerbian_SetTrue_SelectsSerbian()
    {
        var (vm, _, _) = Build();

        vm.IsRegionFormatSerbian = true;

        vm.SelectedRegionFormat.Should().Be(RegionFormatPreference.Serbian);
    }

    [Fact]
    public void SelectedRegionFormat_Serbian_UnchecksSystemRadio()
    {
        var (vm, _, _) = Build();

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;

        vm.IsRegionFormatSystem.Should().BeFalse();
    }

    [Fact]
    public async Task SelectedRegionFormat_Serbian_AppliesAndSavesSerbian()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, handler) = Build(regionFormat: regionFormat);

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;

        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Key: "RegionFormat", Value: "sr" }),
            "the region format preference 'sr' to be saved",
            cancellationToken: TestContext.Current.CancellationToken);
        regionFormat.Preference.Should().Be(RegionFormatPreference.Serbian);
    }

    /// <summary>
    /// Picks Serbian, then English while the Serbian save is still running, then lets that save finish.
    /// Returns the service and the preference codes sent to the handler, in order.
    /// </summary>
    private static async Task<(RegionFormatService Service, List<string> Saved)> PickTwiceDuringPendingSaveAsync()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, handler) = Build(regionFormat: regionFormat);
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        var saved = new List<string>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(Result<VoidResult, Error>.Success(VoidResult.Value)));
        handler.When(x => x.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>()))
            .Do(ci => saved.Add(ci.Arg<SetUserPreferenceCommand>().Value));

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;  // first save is now in flight
        vm.SelectedRegionFormat = RegionFormatPreference.English;  // must be queued, not dropped
        firstSave.SetResult(Result<VoidResult, Error>.Success(VoidResult.Value));

        await Eventually.UntilAsync(() => saved.Count >= 2, "both preference saves to be sent",
            cancellationToken: TestContext.Current.CancellationToken);
        return (regionFormat, saved);
    }

    [Fact]
    public async Task SelectedRegionFormat_PickedWhilePreviousSaveRuns_SavesEveryChoiceInOrder()
    {
        var (_, saved) = await PickTwiceDuringPendingSaveAsync();

        saved.Should().Equal("sr", "en");
    }

    [Fact]
    public async Task SelectedRegionFormat_PickedWhilePreviousSaveRuns_AppliesLatestChoice()
    {
        var (regionFormat, _) = await PickTwiceDuringPendingSaveAsync();

        regionFormat.Preference.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public async Task SelectedRegionFormat_PreviousSaveThrows_StillSavesNextChoice()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, handler) = Build(regionFormat: regionFormat);
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<Result<VoidResult, Error>>(new InvalidOperationException("disk full")),
                _ => Task.FromResult(Result<VoidResult, Error>.Success(VoidResult.Value)));

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;
        vm.SelectedRegionFormat = RegionFormatPreference.English;

        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Value: "en" }),
            "the second choice to be saved after the first save threw",
            cancellationToken: TestContext.Current.CancellationToken);
        regionFormat.Preference.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public async Task SetRegionFormatCommand_English_AppliesEnglish()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, _) = Build(regionFormat: regionFormat);

        await vm.SetRegionFormatCommand.Execute(RegionFormatPreference.English);

        regionFormat.Preference.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public async Task SetRegionFormatCommand_English_SavesEnCode()
    {
        var (vm, _, handler) = Build();

        await vm.SetRegionFormatCommand.Execute(RegionFormatPreference.English);

        await handler.Received(1).HandleAsync(
            Arg.Is<SetUserPreferenceCommand>(c => c!.Key == UserPreferenceKeys.REGION_FORMAT && c.Value == "en"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetRegionFormatCommand_SaveFails_ShowsSaveFailedMessage()
    {
        var (vm, _, _) = Build(saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        await vm.SetRegionFormatCommand.Execute(RegionFormatPreference.English);

        vm.RegionFormatError.Should().Be("RegionFormat_SaveFailed");
    }

    [Fact]
    public async Task SetRegionFormatCommand_SaveFails_StillApplies()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, _) = Build(regionFormat: regionFormat, saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        await vm.SetRegionFormatCommand.Execute(RegionFormatPreference.English);

        regionFormat.Preference.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public void RegionFormatSystemLabel_EnglishUsSystem_ShowsSystemExamples()
    {
        // en-US: the one OS culture whose formats are the same on every ICU version.
        var (vm, _, _) = Build(regionFormat: DesktopTestDoubles.RegionFormat("en-US"));

        vm.RegionFormatSystemLabel.Should().Be("System (1,234.56 · 3/15/2026)");
    }

    [Fact]
    public void RegionFormatSystemLabel_ThaiSystem_ShowsGregorianYear()
    {
        var (vm, _, _) = Build(regionFormat: DesktopTestDoubles.RegionFormat("th-TH"));

        vm.RegionFormatSystemLabel.Should().Contain("2026");
    }

    [Fact]
    public void RegionFormatSerbianLabel_EnglishSystem_ShowsSerbianExamples()
    {
        var (vm, _, _) = Build(regionFormat: DesktopTestDoubles.RegionFormat("en-US"));

        vm.RegionFormatSerbianLabel.Should().Be("Serbian (1.234,56 · 15.03.2026.)");
    }

    [Fact]
    public void RegionFormatSystemLabel_SerbianApplied_StillShowsSystemExamples()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat("en-US");
        regionFormat.Apply(RegionFormatPreference.Serbian);

        var (vm, _, _) = Build(regionFormat: regionFormat);

        vm.RegionFormatSystemLabel.Should().Be("System (1,234.56 · 3/15/2026)");
    }

    [Fact]
    public void RegionFormatEnglishLabel_SerbianSystem_ShowsEnglishExamples()
    {
        var (vm, _, _) = Build(regionFormat: DesktopTestDoubles.RegionFormat("sr-Latn-RS"));

        vm.RegionFormatEnglishLabel.Should().Be("English (1,234.56 · 2026-03-15)");
    }
}
