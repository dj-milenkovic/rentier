using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using NSubstitute;
using Rentier.Desktop.Composition;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests.Desktop.Composition;

/// <summary>
/// #192: the desktop lifetime shows the main window once, right after
/// <c>OnFrameworkInitializationCompleted</c> returns, and ignores a window assigned later. Startup
/// that really waits (the Linux keyring connect did) used to leave the app running with no window.
/// </summary>
[Trait("Category", "UI")]
public class MainWindowStartupTests
{
    private static IClassicDesktopStyleApplicationLifetime Lifetime() =>
        Substitute.For<IClassicDesktopStyleApplicationLifetime>();

    [AvaloniaFact]
    public void Open_InitializationStillRunning_AssignsMainWindowBeforeReturning()
    {
        var desktop = Lifetime();
        var pending = new TaskCompletionSource<MainWindowViewModel>();

        _ = MainWindowStartup.Open(desktop, () => pending.Task);

        desktop.MainWindow.Should().BeOfType<MainWindow>();
    }

    [AvaloniaFact]
    public void Open_InitializationStillRunning_WindowHasNoViewModelYet()
    {
        var desktop = Lifetime();
        var pending = new TaskCompletionSource<MainWindowViewModel>();

        _ = MainWindowStartup.Open(desktop, () => pending.Task);

        desktop.MainWindow!.DataContext.Should().BeNull("the window shows its loading state until startup finishes");
    }

    [AvaloniaFact]
    public async Task Open_InitializationFails_ShowsErrorInTheSameWindow()
    {
        var desktop = Lifetime();

        var completion = MainWindowStartup.Open(
            desktop, () => Task.FromException<MainWindowViewModel>(new InvalidOperationException("boom")));
        await completion;
        Dispatcher.UIThread.RunJobs();

        desktop.MainWindow!.Content.Should().BeOfType<TextBlock>()
            .Which.Text.Should().Contain("boom");
    }

    [AvaloniaFact]
    public async Task Open_InitializationFails_CompletesWithoutFaulting()
    {
        var desktop = Lifetime();

        var completion = MainWindowStartup.Open(
            desktop, () => Task.FromException<MainWindowViewModel>(new InvalidOperationException("boom")));
        var wait = async () => await completion;

        await wait.Should().NotThrowAsync("the caller discards the task, so a fault would go unobserved");
    }

    private static bool CloseWindowAndReport(Window window)
    {
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        Dispatcher.UIThread.RunJobs();
        return closed;
    }

    [AvaloniaFact]
    public void Open_CloseRequestedWhileInitializing_KeepsWindowOpen()
    {
        var desktop = Lifetime();
        var pending = new TaskCompletionSource<MainWindowViewModel>();
        _ = MainWindowStartup.Open(desktop, () => pending.Task);
        var window = desktop.MainWindow!;
        window.Show();

        var closed = CloseWindowAndReport(window);

        pending.SetResult(null!);
        Dispatcher.UIThread.RunJobs();
        closed.Should().BeFalse();
    }

    [AvaloniaFact]
    public async Task Open_CloseRequestedWhileInitializing_ClosesWindowOnceStartupFinishes()
    {
        var desktop = Lifetime();
        var pending = new TaskCompletionSource<MainWindowViewModel>();
        var completion = MainWindowStartup.Open(desktop, () => pending.Task);
        var window = desktop.MainWindow!;
        window.Show();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();

        pending.SetResult(null!);
        await completion;
        Dispatcher.UIThread.RunJobs();

        closed.Should().BeTrue();
    }

    [AvaloniaFact]
    public async Task Open_InitializationFinished_DoesNotHoldClose()
    {
        var desktop = Lifetime();
        var completion = MainWindowStartup.Open(desktop, () => Task.FromResult<MainWindowViewModel>(null!));
        await completion;
        var window = desktop.MainWindow!;
        window.Show();

        var closed = CloseWindowAndReport(window);

        closed.Should().BeTrue();
    }

    [Fact]
    public void StartupErrorText_WithLogDirectory_NamesLogFolder()
    {
        MainWindowStartup.StartupErrorText("boom", "/logs")
            .Should().Contain("Details were written to the log folder:\n/logs");
    }

    [Fact]
    public void StartupErrorText_NoLogDirectory_OmitsLogFolderLine()
    {
        MainWindowStartup.StartupErrorText("boom", null)
            .Should().Be("Rentier failed to start:\n\nboom");
    }
}
