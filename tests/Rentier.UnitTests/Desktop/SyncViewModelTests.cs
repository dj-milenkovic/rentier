using Rentier.Tests.Common.Async;
using Rentier.Tests.Common.Globalization;
using Rentier.Desktop.Services;
using Rentier.Desktop.Resources;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using FluentAssertions;
using NSubstitute;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;
using Rentier.Tests.Common.Fakes;

namespace Rentier.UnitTests.Desktop;

public class SyncViewModelTests
{
    // ── Helpers ──────────────────────────────────────────────────────────────

    private static ISyncAllCommandHandler MakeHandler(
        Result<SyncAllResult, Error>? result = null)
    {
        var h = Substitute.For<ISyncAllCommandHandler>();
        h.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result
                ?? Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, []))));
        return h;
    }

    private static SyncViewModel CreateVm(
        ISyncAllCommandHandler? handler = null,
        TimeProvider? timeProvider = null,
        ILocalizationService? localization = null)
        => new(
            handler ?? MakeHandler(),
            timeProvider ?? TestClock.Provider(),
            ImmediateSequencer.Instance,
            localization);

    private static LocalizationService Serbian()
    {
        var loc = new LocalizationService();
        loc.SetCulture("sr-Latn");
        return loc;
    }

    /// <summary>A date as the DatePicker hands it over: midnight of the picked local day.</summary>
    private static DateTimeOffset Picked(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    // 2025-12-31 23:30 UTC is already 2026-01-01 00:30 in Serbia (UTC+1).
    private static FixedTimeProvider SerbianNewYearClock() =>
        new(new DateTimeOffset(2025, 12, 31, 23, 30, 0, TimeSpan.Zero),
            FixedTimeProvider.FixedOffsetZone(TimeSpan.FromHours(1)));

    // ── Tests ────────────────────────────────────────────────────────────────

    [Fact]
    public void Constructor_InitializesWithEmptyLog()
    {
        var vm = CreateVm();

        vm.LogEntries.Should().BeEmpty();
        vm.ErrorMessage.Should().BeNull();
        vm.SummaryMessage.Should().BeEmpty();
        vm.HasErrors.Should().BeFalse();
        vm.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task SyncCommand_Execute_SetsIsRunning()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcs = new TaskCompletionSource<Result<SyncAllResult, Error>>();
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                started.TrySetResult();
                return tcs.Task;
            });

        var vm = CreateVm(handler);

        using var _ = vm.Activator.Activate();

        var runningValues = new List<bool>();
        vm.WhenAnyValue(x => x.IsRunning).Subscribe(v => runningValues.Add(v));

        var execution = vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        await Eventually.WithinAsync(started.Task, "the sync handler to start",
            cancellationToken: TestContext.Current.CancellationToken);
        tcs.SetResult(Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, [])));
        await Eventually.WithinAsync(execution, "the sync command to finish",
            cancellationToken: TestContext.Current.CancellationToken);

        runningValues.Should().Contain(true);
    }

    [Fact]
    public async Task SyncCommand_OnSuccess_PopulatesLogEntries()
    {
        var progress = Array.Empty<SyncProgressEntry>();
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(async ci =>
            {
                var p = ci.ArgAt<IProgress<SyncProgressEntry>>(1);
                p.Report(new SyncProgressEntry(DateTimeOffset.Now, "Starting...", SyncProgressSeverity.Info));
                await Task.Yield();
                return Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, []));
            });

        var vm = new SyncViewModel(handler, TestClock.Provider(), ImmediateSequencer.Instance);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.LogEntries.Should().NotBeEmpty();
    }

    [Fact]
    public async Task SyncCommand_OnSuccess_SetsSummaryMessage()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 2, 3, 4, [])));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.SummaryMessage.Should().Contain("4 filing(s) created");
        vm.SummaryMessage.Should().Contain("0 error(s)");
    }

    [Fact]
    public async Task SyncCommand_OnSuccessWithErrors_SetsHasErrors()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, ["some error"])));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.HasErrors.Should().BeTrue();
    }

    [Fact]
    public async Task SyncCommand_OnSuccessNoErrors_LogEntriesPreservedForInspection()
    {
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(async ci =>
            {
                var p = ci.ArgAt<IProgress<SyncProgressEntry>>(1);
                p.Report(new SyncProgressEntry(DateTimeOffset.Now, "Downloading email 1/2: Dividend notice", SyncProgressSeverity.Info));
                p.Report(new SyncProgressEntry(DateTimeOffset.Now, "Downloading email 2/2: Interest notice", SyncProgressSeverity.Info));
                await Task.Yield();
                return Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 2, 1, 1, []));
            });

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.LogEntries.Should().HaveCount(2);
        vm.LogEntries.Should().Contain(e => e.Message.Contains("Dividend notice"));
        vm.LogEntries.Should().Contain(e => e.Message.Contains("Interest notice"));
    }

    [Fact]
    public async Task SyncCommand_OnSuccessNoErrors_SummaryMessageRemainsVisible()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 3, 2, 2, [])));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.SummaryMessage.Should().NotBeNullOrEmpty();
        vm.SummaryMessage.Should().Contain("2 filing(s) created");
        vm.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task SyncCommand_AfterSuccess_IsRunningFalseAndCommandCanRerun()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, [])));

        var vm = CreateVm(handler);
        using var _ = vm.Activator.Activate();

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.IsRunning.Should().BeFalse();

        bool? canExecute = null;
        vm.SyncCommand.CanExecute.Subscribe(v => canExecute = v);
        canExecute.Should().BeTrue("user should be able to re-run sync from the same page");
    }

    [Fact]
    public async Task SyncCommand_OnFailure_ErrorMessageAndSummaryVisibleForInspection()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Failure(new Error("SYNC_FAILED", "IMAP connection refused")));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("IMAP connection refused");
        vm.SummaryMessage.Should().NotBeNullOrEmpty();
        vm.HasErrors.Should().BeTrue();
        vm.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task SyncCommand_OnSuccessWithErrors_SummaryAndErrorsBothVisible()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 2, 1, 1, ["Exchange rate not found for AAPL"])));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.HasErrors.Should().BeTrue();
        vm.SummaryMessage.Should().Contain("1 filing(s) created");
        vm.ErrorSummaryMessage.Should().NotBeNullOrEmpty();
        vm.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task SyncCommand_OnFailure_SetsErrorMessage()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Failure(new Error("SYNC_FAILED", "Connection refused")));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Connection refused");
    }

    [Fact]
    public async Task SyncCommand_OnFailure_SetsHasErrors()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Failure(new Error("SYNC_FAILED", "Connection refused")));

        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.HasErrors.Should().BeTrue();
    }

    [Fact]
    public async Task CancelCommand_WhenRunning_CancelsToken()
    {
        CancellationToken capturedToken = default;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcs = new TaskCompletionSource<Result<SyncAllResult, Error>>();

        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(async ci =>
            {
                capturedToken = ci.ArgAt<CancellationToken>(2);
                started.TrySetResult();
                return await tcs.Task;
            });

        var vm = new SyncViewModel(handler, TestClock.Provider());
        using var _ = vm.Activator.Activate();

        var pendingExecution = vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        await Eventually.WithinAsync(started.Task, "the sync handler to start",
            cancellationToken: TestContext.Current.CancellationToken);

        await vm.CancelCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        tcs.SetCanceled(capturedToken);

        // CancellationTokenSource.Cancel is synchronous: the token is cancelled once CancelCommand returns.
        capturedToken.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task SyncCommand_ClearsLogOnEachExecution()
    {
        var handler = MakeHandler(
            Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, [])));

        var vm = CreateVm(handler);

        // First run — add an entry manually to simulate prior state
        vm.LogEntries.Add(new SyncProgressEntryViewModel(
            new SyncProgressEntry(DateTimeOffset.Now, "Old entry", SyncProgressSeverity.Info)));

        // Second run
        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.LogEntries.Should().NotContain(e => e.Message == "Old entry");
    }

    [Fact]
    public async Task ProgressCallback_AddsEntriesToLog()
    {
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(async ci =>
            {
                var p = ci.ArgAt<IProgress<SyncProgressEntry>>(1);
                p.Report(new SyncProgressEntry(DateTimeOffset.Now, "Step 1", SyncProgressSeverity.Info));
                p.Report(new SyncProgressEntry(DateTimeOffset.Now, "Step 2", SyncProgressSeverity.Warning));
                await Task.Yield();
                return Result<SyncAllResult, Error>.Success(new SyncAllResult(1, 0, 0, 0, []));
            });

        var vm = new SyncViewModel(handler, TestClock.Provider(), ImmediateSequencer.Instance);

        // Progress<T> captures the SynchronizationContext at creation time and may
        // post callbacks to a thread-pool thread rather than the current thread.
        // Wait for the collection to reach the expected count via CollectionChanged
        // so the test is correct regardless of whether callbacks run synchronously
        // or asynchronously.
        var tcs = new TaskCompletionSource();
        vm.LogEntries.CollectionChanged += (_, _) =>
        {
            if (vm.LogEntries.Count >= 2)
                tcs.TrySetResult();
        };

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        // If callbacks already ran synchronously, TCS is already set; otherwise wait.
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        vm.LogEntries.Should().Contain(e => e.Message == "Step 1");
        vm.LogEntries.Should().Contain(e => e.Message == "Step 2");
    }

    // ── Sync mode derived property tests ────────────────────────────────────

    [Fact]
    public void SelectedSyncMode_Default_IsIncremental()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode.Should().Be(SyncMode.Incremental);
    }

    [Fact]
    public void SelectedSyncMode_ChangeToIncremental_SetsIsReplayModeFalse()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.SelectedSyncMode = SyncMode.Incremental;

        vm.IsReplayMode.Should().BeFalse();
    }

    [Fact]
    public void SelectedSyncMode_ChangeToReplayFromDate_SetsIsReplayFromDateModeTrue()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.ReplayFromDate;

        vm.IsReplayFromDateMode.Should().BeTrue();
    }

    [Fact]
    public void SelectedSyncMode_ChangeToReplayFromDate_SetsIsReplayModeTrue()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.ReplayFromDate;

        vm.IsReplayMode.Should().BeTrue();
    }

    [Fact]
    public void SelectedSyncMode_ChangeToFullReplay_SetsIsFullReplayModeTrue()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.IsFullReplayMode.Should().BeTrue();
    }

    [Fact]
    public void SelectedSyncMode_ChangeToFullReplay_SetsIsReplayModeTrue()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.IsReplayMode.Should().BeTrue();
    }

    [Fact]
    public void SelectedSyncMode_ChangeToFullReplay_SetsIsReplayFromDateModeFalse()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.IsReplayFromDateMode.Should().BeFalse();
    }

    // ── ImpactSummary tests ──────────────────────────────────────────────────

    [Fact]
    public void ImpactSummary_IncrementalSkipExisting_ShowsCorrectText()
    {
        var vm = CreateVm();
        // Default: Incremental

        vm.ImpactSummary.Should().Be("Fetches new emails since last sync. Duplicates are skipped.");
    }

    [Fact]
    public void BuildImpactSummary_SerbianLookup_UsesTranslatedText()
    {
        var text = SyncViewModel.BuildImpactSummary(
            SyncMode.FullReplay, null, key => SrLatnStrings.All[key]);

        text.Should().Be(SrLatnStrings.All["Sync_Impact_FullReplay"]);
    }

    [Fact]
    public void BuildImpactSummary_ReplayFromDate_FormatsDateIntoTranslatedText()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionCulture(RegionFormatPreference.Serbian));
        var text = SyncViewModel.BuildImpactSummary(
            SyncMode.ReplayFromDate,
            new DateTimeOffset(2024, 3, 15, 0, 0, 0, TimeSpan.Zero),
            key => SrLatnStrings.All[key]);

        text.Should().Be("Ponovo preuzima emailove od 15.03.2024. Duplikati se preskaču.");
    }

    [Fact]
    public void ImpactSummary_SerbianLocalization_ShowsTranslatedText()
    {
        var vm = CreateVm(localization: Serbian());

        vm.ImpactSummary.Should().Be(SrLatnStrings.All["Sync_Impact_Incremental"]);
    }

    [Fact]
    public void ImpactSummary_AfterLanguageSwitch_FollowsNewLanguage()
    {
        var loc = Serbian();
        var vm = CreateVm(localization: loc);

        loc.SetCulture("en");

        vm.ImpactSummary.Should().Be("Fetches new emails since last sync. Duplicates are skipped.");
    }

    [Fact]
    public void HasLogEntries_BeforeAnySync_IsFalse()
    {
        var vm = CreateVm();

        vm.HasLogEntries.Should().BeFalse();
    }

    [Fact]
    public async Task HasLogEntries_AfterSyncCancelled_IsTrue()
    {
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(Arg.Any<SyncAllCommand>(), Arg.Any<IProgress<SyncProgressEntry>>(), Arg.Any<CancellationToken>())
            .Returns<Task<Result<SyncAllResult, Error>>>(_ => throw new OperationCanceledException());
        var vm = CreateVm(handler);

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.HasLogEntries.Should().BeTrue();
    }

    [Fact]
    public void ImpactSummary_FullReplay_ShowsAllEmailsText()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.ImpactSummary.Should().Be("Fetches ALL emails in the mailbox. Duplicates are skipped.");
    }

    [Fact]
    public void ImpactSummary_ReplayFromDateWithDate_IncludesFormattedDate()
    {
        using var _ = new CultureScope("en-US");
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = new DateTimeOffset(2024, 3, 15, 0, 0, 0, TimeSpan.Zero);

        vm.ImpactSummary.Should().Contain("3/15/2024");
    }

    // ── ValidationError tests ────────────────────────────────────────────────

    [Fact]
    public void ValidationError_WhenIncrementalMode_IsNull()
    {
        var vm = CreateVm();
        // Default: Incremental — no date required

        vm.ValidationError.Should().BeNull();
    }

    [Fact]
    public void ValidationError_WhenFullReplayMode_IsNull()
    {
        var vm = CreateVm();

        vm.SelectedSyncMode = SyncMode.FullReplay;

        vm.ValidationError.Should().BeNull();
    }

    [Fact]
    public void ValidationError_WhenReplayFromDateModeAndNoDate_ReturnsError()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = null;

        vm.ValidationError.Should().Be("Replay date is required for this mode");
    }

    [Fact]
    public void ValidationError_WhenReplayFromDateModeAndFutureDate_ReturnsError()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(TestClock.TODAY.AddDays(1));

        vm.ValidationError.Should().Be("Replay date cannot be in the future");
    }

    [Fact]
    public void ValidationError_WhenReplayFromDateIsToday_IsNull()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(TestClock.TODAY);

        vm.ValidationError.Should().BeNull();
    }

    [Fact]
    public void ValidationError_LocalTodayAheadOfUtc_LocalTodayIsNotFuture()
    {
        // Regression: the bound used to be the UTC date, so just after local midnight
        // the user's own "today" was rejected as a future date.
        var vm = CreateVm(timeProvider: SerbianNewYearClock());
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(new DateOnly(2026, 1, 1));

        vm.ValidationError.Should().BeNull();
    }

    [Fact]
    public void ValidationError_LocalTodayAheadOfUtc_LocalTomorrowIsFuture()
    {
        var vm = CreateVm(timeProvider: SerbianNewYearClock());
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(new DateOnly(2026, 1, 2));

        vm.ValidationError.Should().Be("Replay date cannot be in the future");
    }

    [Fact]
    public void TodayOffset_LocalTodayAheadOfUtc_IsLocalCalendarDate()
    {
        var vm = CreateVm(timeProvider: SerbianNewYearClock());

        vm.TodayOffset.Should().Be(Picked(new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void TodayOffset_ClockPassesLocalMidnight_FollowsTheClock()
    {
        var clock = SerbianNewYearClock();
        var vm = CreateVm(timeProvider: clock);
        vm.TodayOffset.Should().Be(Picked(new DateOnly(2026, 1, 1)));

        clock.Advance(TimeSpan.FromDays(1));

        vm.TodayOffset.Should().Be(Picked(new DateOnly(2026, 1, 2)));
    }

    [Fact]
    public async Task SyncCommand_ReplayFromLocalToday_PassesReplayDateToHandler()
    {
        // The ViewModel and the Domain must agree on "today": a date the ViewModel accepts
        // must not be rejected by SyncParameters.
        var handler = MakeHandler();
        var vm = CreateVm(handler, SerbianNewYearClock());
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(new DateOnly(2026, 1, 1));

        await vm.SyncCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await handler.Received(1).HandleAsync(
            Arg.Is<SyncAllCommand>(c => c!.Parameters.ReplayFromDate == new DateOnly(2026, 1, 1)),
            Arg.Any<IProgress<SyncProgressEntry>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ValidationError_WhenReplayFromDateModeAndValidPastDate_IsNull()
    {
        var vm = CreateVm();
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        vm.ReplayFromDateOffset = Picked(TestClock.TODAY.AddDays(-1));

        vm.ValidationError.Should().BeNull();
    }

    // ── SyncCommand.CanExecute tests ─────────────────────────────────────────

    [Fact]
    public void SyncCommand_CanExecute_FalseWhenValidationError()
    {
        var vm = CreateVm();
        bool? canExecute = null;
        vm.SyncCommand.CanExecute.Subscribe(v => canExecute = v);

        // Switching to ReplayFromDate with no date set triggers a validation error
        vm.SelectedSyncMode = SyncMode.ReplayFromDate;

        canExecute.Should().BeFalse();
    }

    [Fact]
    public void SyncCommand_CanExecute_TrueWhenNoValidationError()
    {
        var vm = CreateVm();
        // Default: Incremental — no ValidationError

        bool? canExecute = null;
        vm.SyncCommand.CanExecute.Subscribe(v => canExecute = v);

        canExecute.Should().BeTrue();
    }

    // ── ReplayFromDate computed property tests ───────────────────────────────

    [Fact]
    public void ReplayFromDateOffset_WhenSet_UpdatesReplayFromDate()
    {
        var vm = CreateVm();
        var offset = new DateTimeOffset(2024, 6, 15, 0, 0, 0, TimeSpan.Zero);

        vm.ReplayFromDateOffset = offset;

        vm.ReplayFromDate.Should().Be(new DateOnly(2024, 6, 15));
    }

    [Fact]
    public void ReplayFromDateOffset_WhenNull_ReplayFromDateIsNull()
    {
        var vm = CreateVm();

        vm.ReplayFromDateOffset = null;

        vm.ReplayFromDate.Should().BeNull();
    }

    [Fact]
    public async Task SyncCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(Result<SyncAllResult, Error>.Success(new SyncAllResult(0, 0, 0, 0, [])));
            });
        var vm = CreateVm(handler);

        probe.StartUnderMarker(() => vm.SyncCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.SyncCommand.SettleAsync();
    }
}
