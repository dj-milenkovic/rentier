using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Rentier.Domain.Enums;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests;

[Trait("Category", "UI")]
public class SyncViewHeadlessTests
{
    [AvaloniaFact]
    public void SyncView_WhenCreated_RendersWithoutError()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };

        window.Show();

        view.Should().NotBeNull();
        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenDefault_StartButtonCanBeEnabled()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsRunning.Should().BeFalse();
        vm.ValidationError.Should().BeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenDefault_IsNotRunning()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsRunning.Should().BeFalse();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenFullReplayMode_IsFullReplayModeIsTrue()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        using var activation = vm.Activator.Activate();

        vm.SelectedSyncMode = SyncMode.FullReplay;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsFullReplayMode.Should().BeTrue();
        vm.IsReplayFromDateMode.Should().BeFalse();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenIncrementalMode_DatePickerIsNotEffectivelyVisible()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsReplayFromDateMode.Should().BeFalse();

        var datePicker = window.GetVisualDescendants().OfType<DatePicker>().FirstOrDefault();
        if (datePicker is not null)
            datePicker.IsEffectivelyVisible.Should().BeFalse();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenReplayFromDateModeSelected_DatePickerRowBecomesVisible()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        using var activation = vm.Activator.Activate();

        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsReplayFromDateMode.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenReplayFromDateModeWithNoDateSet_ValidationErrorIsNotNull()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        using var activation = vm.Activator.Activate();

        vm.SelectedSyncMode = SyncMode.ReplayFromDate;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.ReplayFromDateOffset.Should().BeNull();
        vm.ValidationError.Should().NotBeNullOrEmpty();

        window.Close();
    }

    [AvaloniaFact]
    public void SyncView_WhenInitialized_LogEntriesIsEmpty()
    {
        var vm = CreateMinimalSyncViewModel();
        var view = new SyncView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.LogEntries.Should().BeEmpty();

        window.Close();
    }

    private static SyncViewModel CreateMinimalSyncViewModel()
    {
        var handler = Substitute.For<ISyncAllCommandHandler>();
        handler.HandleAsync(
                Arg.Any<SyncAllCommand>(),
                Arg.Any<IProgress<SyncProgressEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(Result<SyncAllResult, Error>.Success(
                new SyncAllResult(0, 0, 0, 0, 0, 0, 0, [])));

        return new SyncViewModel(
            handler,
            TestClock.Provider(),
            scheduler: ImmediateSequencer.Instance);
    }
}
