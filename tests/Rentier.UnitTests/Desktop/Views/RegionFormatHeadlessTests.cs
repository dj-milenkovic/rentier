using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// The real <see cref="RegionFormatService"/> sets the process-wide default culture, so these
/// tests must not run alongside others.
/// </summary>
[CollectionDefinition(nameof(ProcessCultureCollection), DisableParallelization = true)]
public sealed class ProcessCultureCollection;

/// <summary>
/// Headless tests for the Region format setting (#262) on Avalonia's real UI thread, whose
/// dispatcher writes the thread's culture back after every operation.
/// </summary>
[Trait("Category", "UI")]
[Collection(nameof(ProcessCultureCollection))]
public class RegionFormatHeadlessTests
{
    [AvaloniaFact]
    public void Apply_AfterAwaitInStartup_LaterUiOperationsUseChosenFormat()
    {
        using var restore = new UiCultureRestore();
        var service = new RegionFormatService();

        // Startup applies the setting in an async continuation, as App.InitializeAsync does.
        Dispatcher.UIThread.Post(async () =>
        {
            await Task.Yield();
            service.Apply(RegionFormatPreference.Serbian);
        });
        Pump();

        FormatInNextUiOperation(1234.56m).Should().Be("1.234,56");
    }

    [AvaloniaFact]
    public void Apply_SystemAfterSerbian_LaterUiOperationsUseSystemFormatAgain()
    {
        using var restore = new UiCultureRestore();
        var service = new RegionFormatService();
        var systemExample = 1234.56m.ToString("N2", service.SystemCulture);
        service.Apply(RegionFormatPreference.Serbian);
        Pump();

        service.Apply(RegionFormatPreference.System);
        Pump();

        FormatInNextUiOperation(1234.56m).Should().Be(systemExample);
    }

    [AvaloniaFact]
    public void Apply_Serbian_NewDashboardViewShowsSerbianTotal()
    {
        using var restore = new UiCultureRestore();
        new RegionFormatService().Apply(RegionFormatPreference.Serbian);
        Pump();
        var vm = LoadedDashboard(totalUnpaid: 1234.56m);

        var window = new Window { Content = new DashboardView { DataContext = vm }, Width = 800, Height = 600 };
        window.Show();
        Pump();

        window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)
            .Should().Contain("1.234,56 RSD");
        window.Close();
    }

    private static string FormatInNextUiOperation(decimal value)
    {
        string? formatted = null;
        Dispatcher.UIThread.Post(() => formatted = value.ToString("N2", CultureInfo.CurrentCulture));
        Pump();
        return formatted!;
    }

    private static DashboardViewModel LoadedDashboard(decimal totalUnpaid)
    {
        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Success(new DashboardDto([], [], 0, 0, 0, totalUnpaid, null)));
        var vm = new DashboardViewModel(handler, navigation: Substitute.For<INavigationService>(), scheduler: ImmediateSequencer.Instance);
        vm.LoadCommand.Execute().Subscribe();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (vm.TotalUnpaidDisplay.Length == 0 && DateTime.UtcNow < deadline)
            Pump();
        return vm;
    }

    /// <summary>Runs queued UI operations, including continuations that arrive shortly.</summary>
    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    /// <summary>
    /// Headless tests share one UI thread: put its culture and the process default back, both
    /// directly and in a UI operation (which the dispatcher then keeps).
    /// </summary>
    private sealed class UiCultureRestore : IDisposable
    {
        private readonly CultureInfo _current = CultureInfo.CurrentCulture;
        private readonly CultureInfo? _default = CultureInfo.DefaultThreadCurrentCulture;

        public void Dispose()
        {
            Restore();
            Dispatcher.UIThread.Post(Restore);
            Dispatcher.UIThread.RunJobs();
        }

        private void Restore()
        {
            CultureInfo.CurrentCulture = _current;
            CultureInfo.DefaultThreadCurrentCulture = _default;
        }
    }
}
