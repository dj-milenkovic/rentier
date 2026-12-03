using ReactiveUI.Primitives;
using ReactiveUI;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests;

[Collection("MainWindowViewModelTests")]
public class MainWindowViewModelTests
{
    private static IAppVersionService BuildAppVersionService(string displayVersion = "v1.2.3")
    {
        var svc = Substitute.For<IAppVersionService>();
        svc.DisplayVersion.Returns(displayVersion);
        return svc;
    }

    private static MainWindowViewModel CreateVm() => CreateVmWithNavigation().Vm;

    /// <summary>The shell over real pages, wired to one <see cref="NavigationService"/> as in production.</summary>
    private static (MainWindowViewModel Vm, INavigationService Navigation) CreateVmWithNavigation()
    {
        var navigation = new NavigationService();
        var localization = ShellTestPages.Localization();
        var vm = new MainWindowViewModel(
            ShellTestPages.Navigation(localization, navigation), localization, DesktopTestDoubles.UpdateService(),
            BuildAppVersionService(), navigation, Substitute.For<IReleaseNotesDialogService>());
        return (vm, navigation);
    }

    // ── Constructor tests ─────────────────────────────────────────────────────

    [Fact]
    public void Constructor_DefaultCurrentViewModel_IsDashboard()
    {
        var vm = CreateVm();

        vm.CurrentViewModel.Should().BeOfType<DashboardViewModel>();
    }

    [Fact]
    public void Constructor_CurrentViewModel_IsDashboardViewModel()
    {
        var vm = CreateVm();

        vm.CurrentViewModel.Should().BeOfType<DashboardViewModel>();
    }

    [Fact]
    public void NavigationEntries_ContainsTwelveEntries()
    {
        var vm = CreateVm();

        // 4 top-level + 1 Settings group header + 7 children
        vm.NavigationEntries.Should().HaveCount(12);
    }

    [Fact]
    public void Constructor_SetsAppVersionText_FromAppVersionServiceDisplayVersion()
    {
        var appVersionService = BuildAppVersionService("v9.9.9");

        var vm = new MainWindowViewModel(
            ShellTestPages.Stub(), ShellTestPages.Localization(), DesktopTestDoubles.UpdateService(),
            appVersionService, new NavigationService(), Substitute.For<IReleaseNotesDialogService>());

        vm.AppVersionText.Should().Be("v9.9.9");
    }

    // ── Navigation tests ──────────────────────────────────────────────────────

    [Fact]
    public void SelectedEntry_WhenChangedToFilings_CurrentViewModelIsFilingsViewModel()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        var filingsEntry = vm.NavigationEntries.First(e => e.ViewModel is FilingsViewModel);

        vm.SelectedEntry = filingsEntry;

        vm.CurrentViewModel.Should().BeOfType<FilingsViewModel>();
    }

    [Fact]
    public void SelectedEntry_WhenChangedToSync_CurrentViewModelIsSyncViewModel()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        var syncEntry = vm.NavigationEntries.First(e => e.ViewModel is SyncViewModel);

        vm.SelectedEntry = syncEntry;

        vm.CurrentViewModel.Should().BeOfType<SyncViewModel>();
    }

    // ── Cross-VM navigation (Reports → Filings) ───────────────────────────────

    [Fact]
    public void Navigate_ToFilingsWithReportId_SetsReportIdFilterOnFilingsViewModel()
    {
        var vm = CreateVm();
        var reportId = Guid.NewGuid();
        var reportsVm = (ReportsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is ReportsViewModel).ViewModel!;

        reportsVm.ViewFilingsCommand.Execute(reportId).Subscribe();

        var filingsVm = (FilingsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is FilingsViewModel).ViewModel!;
        filingsVm.ReportIdFilter.Should().Be(reportId);
    }

    [Fact]
    public void Navigate_ToFilingsWithReportId_ChangesCurrentViewModelToFilings()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        var reportId = Guid.NewGuid();
        var reportsVm = (ReportsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is ReportsViewModel).ViewModel!;

        reportsVm.ViewFilingsCommand.Execute(reportId).Subscribe();

        vm.CurrentViewModel.Should().BeOfType<FilingsViewModel>();
    }

    // ── ReportIdFilter cleared on back-navigation (Bug #2 regression tests) ──

    [Fact]
    public void Navigate_FromDashboardToFilings_ClearsReportIdFilter()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        var reportId = Guid.NewGuid();
        var reportsVm = (ReportsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is ReportsViewModel).ViewModel!;
        reportsVm.ViewFilingsCommand.Execute(reportId).Subscribe();

        var filingsVm = (FilingsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is FilingsViewModel).ViewModel!;
        filingsVm.ReportIdFilter.Should().Be(reportId); // precondition

        var dashboardVm = (DashboardViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is DashboardViewModel).ViewModel!;
        dashboardVm.NavigateToFilingsCommand.Execute().Subscribe();

        filingsVm.ReportIdFilter.Should().BeNull();
    }

    [Fact]
    public void Navigate_BackFromManualFilingCancel_ClearsReportIdFilter()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        var reportId = Guid.NewGuid();
        var reportsVm = (ReportsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is ReportsViewModel).ViewModel!;
        reportsVm.ViewFilingsCommand.Execute(reportId).Subscribe();

        var filingsVm = (FilingsViewModel)vm.NavigationEntries
            .First(e => e.ViewModel is FilingsViewModel).ViewModel!;
        filingsVm.ReportIdFilter.Should().Be(reportId); // precondition

        filingsVm.NewFilingCommand.Execute().Subscribe();
        var manualVm = vm.CurrentViewModel as ManualFilingViewModel;
        manualVm.Should().NotBeNull();

        manualVm!.CancelCommand.Execute().Subscribe();

        filingsVm.ReportIdFilter.Should().BeNull();
    }

    // ── Navigation requests raised through INavigationService ─────────────────

    [Fact]
    public void NavigateToManualFiling_CalledTwice_OpensFreshFormEachTime()
    {
        var (vm, navigation) = CreateVmWithNavigation();
        using var _ = vm.Activator.Activate();
        navigation.NavigateToManualFiling();
        var first = vm.CurrentViewModel;

        navigation.NavigateToManualFiling();

        vm.CurrentViewModel.Should().BeOfType<ManualFilingViewModel>().And.NotBeSameAs(first);
    }

    [Fact]
    public void NavigateToManualFiling_Called_DoesNotAddSidebarEntry()
    {
        var (vm, navigation) = CreateVmWithNavigation();
        using var _ = vm.Activator.Activate();

        navigation.NavigateToManualFiling();

        vm.NavigationEntries.Should().NotContain(e => e.ViewModel is ManualFilingViewModel);
    }

    // ── Sidebar labels follow the UI language ─────────────────────────────────

    private static (MainWindowViewModel Vm, Signal<string> CultureChanged) CreateVmOver(
        ILocalizationService localization, params NavigationEntry[] entries)
    {
        var cultureChanged = new Signal<string>();
        localization.CultureChanged.Returns(cultureChanged);
        var vm = new MainWindowViewModel(
            new ShellNavigation(entries, () => ShellTestPages.ManualFiling(new NavigationService())),
            localization, DesktopTestDoubles.UpdateService(), BuildAppVersionService(),
            new NavigationService(), Substitute.For<IReleaseNotesDialogService>(), ImmediateSequencer.Instance);
        return (vm, cultureChanged);
    }

    [Fact]
    public void CultureChanged_EntryWithLabelKey_RelabelsFromLocalization()
    {
        var localization = Substitute.For<ILocalizationService>();
        localization["Nav_Dashboard"].Returns("Kontrolna tabla");
        var entry = new NavigationEntry("Dashboard", new StubPage()) { LabelKey = "Nav_Dashboard" };
        var (vm, cultureChanged) = CreateVmOver(localization, entry);
        using var _ = vm.Activator.Activate();

        cultureChanged.OnNext("sr-Latn");

        entry.Label.Should().Be("Kontrolna tabla");
    }

    [Fact]
    public void CultureChanged_EntryWithoutLabelKey_KeepsLabel()
    {
        var localization = Substitute.For<ILocalizationService>();
        var entry = new NavigationEntry("Fixed", new StubPage());
        var (vm, cultureChanged) = CreateVmOver(localization, entry);
        using var _ = vm.Activator.Activate();

        cultureChanged.OnNext("sr-Latn");

        entry.Label.Should().Be("Fixed");
    }

    private sealed class StubPage : ReactiveObject;
}
