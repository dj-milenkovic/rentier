using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Rentier.Tests.Common.Async;
using ReactiveUI.Primitives;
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

    private static readonly Result<VoidResult, Error> SAVE_OK = Result<VoidResult, Error>.Success(VoidResult.Value);

    private static void ThrowOnSetCulture(ILocalizationService loc, string code) =>
        loc.When(x => x.SetCulture(code)).Do(_ => throw new InvalidOperationException("bad culture"));

    private static List<bool> RecordSaveExecuting(AppearanceSettingsViewModel vm)
    {
        var states = new List<bool>();
        vm.SaveLanguageCommand.IsExecuting.Subscribe(state => states.Add(state));
        return states;
    }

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
        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";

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

    [Fact]
    public async Task SelectLanguage_SaveReturnsFailure_ShowsSaveFailedMessage()
    {
        var (vm, _, _) = Build("sr-Latn", saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        vm.SelectedLanguage = "en";

        await Eventually.UntilAsync(
            () => vm.LanguageError == "Language_SaveFailed",
            "the language save failure to be shown",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SelectLanguage_SaveThrows_ShowsSaveFailedMessage()
    {
        var (vm, _, handler) = Build("sr-Latn");
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Result<VoidResult, Error>>(new InvalidOperationException("disk full")));

        vm.SelectedLanguage = "en";

        await Eventually.UntilAsync(
            () => vm.LanguageError == "Language_SaveFailed",
            "the language save exception to be shown",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SelectLanguage_PreviousSaveThrows_StillSavesNextChoice()
    {
        var (vm, _, handler) = Build("sr-Latn");
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<Result<VoidResult, Error>>(new InvalidOperationException("disk full")),
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";

        await WaitForSavedLanguageAsync(handler, "sr-Latn");
    }

    [Fact]
    public async Task SelectLanguage_PickedWhilePreviousSaveRuns_SavesEveryChoiceInOrder()
    {
        var (vm, _, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        var saved = new List<string>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(SAVE_OK));
        handler.When(x => x.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>()))
            .Do(ci => saved.Add(ci.Arg<SetUserPreferenceCommand>().Value));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        firstSave.SetResult(SAVE_OK);

        await Eventually.UntilAsync(() => saved.Count >= 2, "both language saves to be sent",
            cancellationToken: TestContext.Current.CancellationToken);
        saved.Should().Equal("en", "sr-Latn");
    }

    [Fact]
    public async Task SelectLanguage_SaveSucceedsAfterFailure_ClearsSaveFailedMessage()
    {
        var (vm, _, handler) = Build("sr-Latn");
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))),
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedLanguage = "en";
        await Eventually.UntilAsync(
            () => vm.LanguageError == "Language_SaveFailed",
            "the language save failure to be shown",
            cancellationToken: TestContext.Current.CancellationToken);
        vm.SelectedLanguage = "sr-Latn";

        await Eventually.UntilAsync(
            () => vm.LanguageError is null,
            "the save failure message to clear",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SelectLanguage_SaveFails_StillAppliesCulture()
    {
        var (vm, loc, _) = Build("sr-Latn", saveResult: Result<VoidResult, Error>.Failure(new Error("DB", "locked")));

        vm.SelectedLanguage = "en";

        await Eventually.UntilAsync(
            () => vm.LanguageError == "Language_SaveFailed",
            "the language save failure to be shown",
            cancellationToken: TestContext.Current.CancellationToken);
        loc.Received(1).SetCulture("en");
    }

    [Fact]
    public async Task SelectLanguage_SecondPickWhileFirstSavePending_AppliesSecondCultureImmediately()
    {
        var (vm, loc, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        await WaitForSavedLanguageAsync(handler, "en");

        loc.Received(1).SetCulture("sr-Latn");
        firstSave.SetResult(SAVE_OK);
    }

    [Fact]
    public async Task SelectLanguage_SecondPickWhileFirstSavePending_DoesNotStartSecondSaveUntilFirstCompletes()
    {
        var (vm, _, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        await WaitForSavedLanguageAsync(handler, "en");
        var secondSaveStartedEarly = handler.ReceivedCalls().Count(c => c.GetArguments()[0] is SetUserPreferenceCommand { Value: "sr-Latn" });
        firstSave.SetResult(SAVE_OK);
        await WaitForSavedLanguageAsync(handler, "sr-Latn");

        secondSaveStartedEarly.Should().Be(0);
    }

    [Fact]
    public async Task SelectLanguage_FailureThenSuccessThenFailure_ShowsSaveFailedMessageAgain()
    {
        var (vm, _, handler) = Build("sr-Latn");
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))),
                _ => Task.FromResult(SAVE_OK),
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))));

        vm.SelectedLanguage = "en";
        await Eventually.UntilAsync(() => vm.LanguageError is not null, "the first failure",
            cancellationToken: TestContext.Current.CancellationToken);
        vm.SelectedLanguage = "sr-Latn";
        await Eventually.UntilAsync(() => vm.LanguageError is null, "the success to clear the message",
            cancellationToken: TestContext.Current.CancellationToken);
        vm.SelectedLanguage = "en";

        await Eventually.UntilAsync(() => vm.LanguageError == "Language_SaveFailed", "the message to reappear",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [AvaloniaFact]
    public void SelectLanguage_SetCultureThrows_ShowsApplyFailedMessage()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        vm.LanguageError.Should().Be("Language_ApplyFailed");
    }

    [AvaloniaFact]
    public void SelectLanguage_SetCultureThrows_DoesNotStartSave()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");
        var executing = RecordSaveExecuting(vm);

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        executing.Should().NotContain(true);
    }

    [AvaloniaFact]
    public void SelectLanguage_SetCultureThrows_RestoresPreviousCulture()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");

        vm.SelectedLanguage = "en";
        var restoredBeforeRevertRan = loc.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ILocalizationService.SetCulture) && c.GetArguments()[0] is "sr-Latn");
        Dispatcher.UIThread.RunJobs();

        restoredBeforeRevertRan.Should().Be(1);
    }

    [AvaloniaFact]
    public void SelectLanguage_SetCultureThrows_RevertsSelectionToAppliedLanguage()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        vm.SelectedLanguage.Should().Be("sr-Latn");
    }

    [AvaloniaFact]
    public void SelectLanguage_SetCultureThrows_RaisesIsSrLatnOnRevert()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectedLanguage = "en";
        raised.Clear();
        Dispatcher.UIThread.RunJobs();

        raised.Should().Contain(nameof(AppearanceSettingsViewModel.IsSrLatn));
    }

    [AvaloniaFact]
    public void SelectLanguage_RevertedSelection_DoesNotApplyAgain()
    {
        var (vm, loc, _) = Build("sr-Latn");
        ThrowOnSetCulture(loc, "en");

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        loc.Received(1).SetCulture("sr-Latn");
    }

    [AvaloniaFact]
    public void SelectLanguage_RetrySucceedsBeforeRevertRuns_KeepsRetriedLanguage()
    {
        var (vm, loc, _) = Build("sr-Latn");
        var enCalls = 0;
        loc.When(x => x.SetCulture("en")).Do(_ =>
        {
            if (enCalls++ == 0)
                throw new InvalidOperationException("bad culture");
        });

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        vm.SelectedLanguage.Should().Be("en");
    }

    [AvaloniaFact]
    public void SelectLanguage_RestoreAlsoThrows_RevertsSelection()
    {
        var (vm, loc, _) = Build("sr-Latn");
        loc.When(x => x.SetCulture(Arg.Any<string>())).Do(_ => throw new InvalidOperationException("bad culture"));

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        vm.SelectedLanguage.Should().Be("sr-Latn");
    }

    [AvaloniaFact]
    public void SelectLanguage_RestoreAlsoThrows_DoesNotStartSave()
    {
        var (vm, loc, _) = Build("sr-Latn");
        loc.When(x => x.SetCulture(Arg.Any<string>())).Do(_ => throw new InvalidOperationException("bad culture"));
        var executing = RecordSaveExecuting(vm);

        vm.SelectedLanguage = "en";
        Dispatcher.UIThread.RunJobs();

        executing.Should().NotContain(true);
    }

    [AvaloniaFact]
    public void SelectLanguage_ApplyFailsAfterSaveFailed_ShowsApplyFailedMessage()
    {
        var (vm, loc, handler) = Build("sr-Latn");
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))));
        vm.SelectedLanguage = "en";
        Eventually.UntilAsync(() => vm.LanguageError == "Language_SaveFailed", "the save failure to be shown",
            cancellationToken: TestContext.Current.CancellationToken).PumpUntilCompleted();
        ThrowOnSetCulture(loc, "sr-Latn");

        vm.SelectedLanguage = "sr-Latn";
        Dispatcher.UIThread.RunJobs();

        vm.LanguageError.Should().Be("Language_ApplyFailed");
    }

    [AvaloniaFact]
    public void SelectLanguage_SaveSucceedsWhileApplyFailed_KeepsApplyFailedMessage()
    {
        var (vm, loc, handler) = Build("sr-Latn");
        var pendingSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => pendingSave.Task);
        vm.SelectedLanguage = "en";
        ThrowOnSetCulture(loc, "sr-Latn");
        vm.SelectedLanguage = "sr-Latn";

        pendingSave.SetResult(SAVE_OK);
        vm.SaveLanguageCommand.SettleAsync().PumpUntilCompleted();
        Dispatcher.UIThread.RunJobs();

        vm.LanguageError.Should().Be("Language_ApplyFailed");
    }

    [AvaloniaFact]
    public void SelectLanguage_ApplySucceedsAfterApplyFailure_ShowsSaveFailedWhenSaveStillFailed()
    {
        var (vm, loc, handler) = Build("sr-Latn");
        var secondSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))),
                _ => secondSave.Task);
        var srCalls = 0;
        loc.When(x => x.SetCulture("sr-Latn")).Do(_ =>
        {
            if (srCalls++ == 0)
                throw new InvalidOperationException("bad culture");
        });
        vm.SelectedLanguage = "en";
        Eventually.UntilAsync(() => vm.LanguageError == "Language_SaveFailed", "the save failure to be shown",
            cancellationToken: TestContext.Current.CancellationToken).PumpUntilCompleted();
        vm.SelectedLanguage = "sr-Latn";
        Dispatcher.UIThread.RunJobs();

        vm.SelectedLanguage = "sr-Latn";

        vm.LanguageError.Should().Be("Language_SaveFailed");
        secondSave.SetResult(SAVE_OK);
        vm.SaveLanguageCommand.SettleAsync().PumpUntilCompleted();
    }

    [Fact]
    public async Task SelectLanguage_ThreeRapidPicksMiddleSaveFails_SavesAllInPickOrder()
    {
        var (vm, _, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        var saved = new List<string>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))),
                _ => Task.FromResult(SAVE_OK));
        handler.When(x => x.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>()))
            .Do(ci => saved.Add(ci.Arg<SetUserPreferenceCommand>().Value));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        vm.SelectedLanguage = "en";
        firstSave.SetResult(SAVE_OK);

        await Eventually.UntilAsync(() => saved.Count >= 3, "all three language saves to be sent",
            cancellationToken: TestContext.Current.CancellationToken);
        saved.Should().Equal("en", "sr-Latn", "en");
    }

    [Fact]
    public async Task SelectLanguage_ThreeRapidPicksMiddleSaveFails_ClearsErrorWhenLastSaveSucceeds()
    {
        var (vm, _, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(Result<VoidResult, Error>.Failure(new Error("DB", "locked"))),
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedLanguage = "en";
        vm.SelectedLanguage = "sr-Latn";
        vm.SelectedLanguage = "en";
        firstSave.SetResult(SAVE_OK);

        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Count() >= 3 && vm.LanguageError is null,
            "the last save to clear the error",
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [AvaloniaFact]
    public void SelectLanguage_ApplyFailsWhileEarlierSaveQueued_SavesNextChoiceButNotFailedOne()
    {
        var (vm, loc, handler) = Build("sr-Latn");
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(SAVE_OK));
        vm.SelectedLanguage = "en";
        ThrowOnSetCulture(loc, "sr-Latn");
        vm.SelectedLanguage = "sr-Latn";
        vm.SelectedLanguage = "fr";

        firstSave.SetResult(SAVE_OK);
        WaitForSavedLanguageAsync(handler, "fr").PumpUntilCompleted();
        Dispatcher.UIThread.RunJobs();

        handler.ReceivedCalls().Select(c => ((SetUserPreferenceCommand)c.GetArguments()[0]!).Value).Should().Equal("en", "fr");
    }

    [Fact]
    public void SelectedLanguage_Set_RaisesIsEnglish()
    {
        var (vm, _, _) = Build("sr-Latn");
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectedLanguage = "en";

        raised.Should().Contain(nameof(AppearanceSettingsViewModel.IsEnglish));
    }

    [Fact]
    public void SelectedLanguage_Set_RaisesIsSrLatn()
    {
        var (vm, _, _) = Build("en");
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectedLanguage = "sr-Latn";

        raised.Should().Contain(nameof(AppearanceSettingsViewModel.IsSrLatn));
    }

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
        var englishOption = AppearanceSettingsViewModel.LanguageOptions
            .First(o => o.Code == "en");
        englishOption.DisplayName.Should().Be("English");

        var serbianOption = AppearanceSettingsViewModel.LanguageOptions
            .First(o => o.Code == "sr-Latn");
        serbianOption.DisplayName.Should().Be("Srpski");
    }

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

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;
        vm.SelectedRegionFormat = RegionFormatPreference.English;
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

    /// <summary>
    /// The save command applies its choice synchronously before it hands the save to the thread pool, so the
    /// applied format shows whether the second save has started without racing the pool.
    /// </summary>
    [Fact]
    public async Task SelectedRegionFormat_SecondPickWhileFirstSavePending_DoesNotStartSecondSaveUntilFirstCompletes()
    {
        var regionFormat = DesktopTestDoubles.RegionFormat();
        var (vm, _, handler) = Build(regionFormat: regionFormat);
        var firstSave = new TaskCompletionSource<Result<VoidResult, Error>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => firstSave.Task,
                _ => Task.FromResult(SAVE_OK));

        vm.SelectedRegionFormat = RegionFormatPreference.Serbian;
        vm.SelectedRegionFormat = RegionFormatPreference.English;
        var appliedWhileFirstSavePending = regionFormat.Preference;
        firstSave.SetResult(SAVE_OK);
        await Eventually.UntilAsync(
            () => handler.ReceivedCalls().Any(c => c.GetArguments()[0] is SetUserPreferenceCommand { Value: "en" }),
            "the second choice to be saved after the first save completed",
            cancellationToken: TestContext.Current.CancellationToken);

        appliedWhileFirstSavePending.Should().Be(
            RegionFormatPreference.Serbian, "the second save must not start while the first is pending");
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
