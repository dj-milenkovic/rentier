using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAssertions;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Rentier.Tests.Common.Fakes;
using Xunit;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;

namespace Rentier.UnitTests;

/// <summary>
/// Headless UI tests for <see cref="MainWindow"/>. Unlike <see cref="MainWindowViewModelTests"/>,
/// these deliberately avoid calling <c>vm.Activator.Activate()</c> directly — activation must
/// happen through the real View lifecycle (Show → Loaded), exactly as it does in production,
/// so these tests catch regressions where the View never triggers ViewModel activation.
/// </summary>
[Trait("Category", "UI")]
[Collection("MainWindowViewModelTests")]
public class MainWindowViewHeadlessTests
{
    private static IAppVersionService BuildAppVersionService(string displayVersion = "v1.2.3")
    {
        var svc = Substitute.For<IAppVersionService>();
        svc.DisplayVersion.Returns(displayVersion);
        return svc;
    }

    private static MainWindowViewModel CreateVm(UpdateCheckResult? updateCheck = null, StrayDataFolder? strayDataFolder = null,
        ILocalizationService? localizer = null)
    {
        var updateService = DesktopTestDoubles.UpdateService();
        if (updateCheck is not null)
        {
            updateService = Substitute.For<IUpdateService>();
            updateService.CheckForUpdatesAsync(Arg.Any<CancellationToken>()).Returns(updateCheck);
        }

        var navigation = new NavigationService();
        var localization = localizer ?? ShellTestPages.Localization();
        return new(ShellTestPages.Navigation(localization, navigation), localization, updateService,
            BuildAppVersionService(), navigation, Substitute.For<IReleaseNotesDialogService>(),
            strayDataFolder: strayDataFolder);
    }

    private static Border StrayDataBar(MainWindow window) => window.GetVisualDescendants().OfType<Border>()
        .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Old Data Folder Warning");

    [AvaloniaFact]
    public void MainWindow_NoStrayDataFolder_HidesWarning()
    {
        var window = new MainWindow(CreateVm());

        window.Show();
        Dispatcher.UIThread.RunJobs();

        StrayDataBar(window).IsVisible.Should().BeFalse();
    }

    [AvaloniaFact]
    public void MainWindow_StrayDataFolder_ShowsWarningWithBothPathsUntilDismissed()
    {
        var vm = CreateVm(
            strayDataFolder: new StrayDataFolder("/old/Rentier", "/new/Rentier"),
            localizer: LocalizationService.CreateEnglish());
        var window = new MainWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var bar = StrayDataBar(window);

        bar.IsVisible.Should().BeTrue();
        vm.StrayDataFolderWarningText.Should().Contain("/old/Rentier").And.Contain("/new/Rentier");

        vm.DismissStrayDataFolderWarningCommand.Execute().Subscribe(_ => { });
        Dispatcher.UIThread.RunJobs();

        bar.IsVisible.Should().BeFalse();
    }

    [AvaloniaFact]
    public void MainWindow_WhenSidebarSelectionChanges_ContentAreaSwapsToSelectedViewModel()
    {
        var vm = CreateVm();
        var window = new MainWindow(vm);

        window.Show();
        Dispatcher.UIThread.RunJobs();

        var filingsEntry = vm.NavigationEntries.First(e => e.ViewModel is FilingsViewModel);
        vm.SelectedEntry = filingsEntry;
        Dispatcher.UIThread.RunJobs();

        vm.CurrentViewModel.Should().BeOfType<FilingsViewModel>();

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_SidebarFooter_DisplaysAppVersionText()
    {
        var vm = CreateVm();
        var window = new MainWindow(vm);

        window.Show();
        Dispatcher.UIThread.RunJobs();

        var versionLabel = window.GetVisualDescendants()
            .OfType<SelectableTextBlock>()
            .FirstOrDefault(t => t.Text == vm.AppVersionText);

        versionLabel.Should().NotBeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_WhenSettingsClickedTwiceInARow_TogglesExpandedBothTimes()
    {
        var vm = CreateVm();
        var window = new MainWindow(vm);

        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var settingsEntry = vm.NavigationEntries.First(e => e.IsGroup);
        var initiallyExpanded = settingsEntry.IsExpanded;

        ListBoxItem FindSettingsContainer() =>
            window.GetVisualDescendants().OfType<ListBoxItem>()
                .First(i => ReferenceEquals(i.DataContext, settingsEntry));

        void ClickSettings()
        {
            var container = FindSettingsContainer();
            var topLeft = container.TranslatePoint(new Point(0, 0), window)!.Value;
            var center = new Point(topLeft.X + container.Bounds.Width / 2, topLeft.Y + container.Bounds.Height / 2);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        ClickSettings();
        var afterFirstClick = settingsEntry.IsExpanded;

        ClickSettings();
        var afterSecondClick = settingsEntry.IsExpanded;

        window.Close();

        afterFirstClick.Should().Be(!initiallyExpanded, "the first click should toggle the group");
        afterSecondClick.Should().Be(initiallyExpanded,
            "the second consecutive click must toggle it back — this is the bug from issue #67");
    }

    private static Border FindLoadingState(Window window) =>
        window.GetVisualDescendants().OfType<Border>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Starting Rentier");

    [AvaloniaFact]
    public void MainWindow_ShownWithoutViewModel_ShowsLoadingState()
    {
        var window = new MainWindow();

        window.Show();
        Dispatcher.UIThread.RunJobs();

        FindLoadingState(window).IsEffectivelyVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_ViewModelAttachedAfterShow_HidesLoadingState()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.DataContext = CreateVm();
        Dispatcher.UIThread.RunJobs();

        FindLoadingState(window).IsEffectivelyVisible.Should().BeFalse();

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_ViewModelAttachedAfterShow_ActivatesViewModel()
    {
        var vm = CreateVm(new UpdateCheckResult(true, "9.9.9"));
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.DataContext = vm;
        Dispatcher.UIThread.RunJobs();

        vm.CurrentUpdateState.Should().Be(UpdateState.UpdateAvailable);

        window.Close();
    }

    private static Border FindUpdateBar(Window window) =>
        window.GetVisualDescendants().OfType<Border>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Update Notification Bar");

    [AvaloniaFact]
    public void MainWindow_UpdateBar_SpansWholeWindowAboveSidebarAndStaysThin()
    {
        var vm = CreateVm(new UpdateCheckResult(true, "9.9.9"));
        var window = new MainWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        vm.CurrentUpdateState.Should().Be(UpdateState.UpdateAvailable);

        var bar = FindUpdateBar(window);
        var sidebar = window.GetVisualDescendants().OfType<Border>().First(b => b.Width == 220);
        var barTop = bar.TranslatePoint(new Point(0, 0), window)!.Value;
        var sidebarTop = sidebar.TranslatePoint(new Point(0, 0), window)!.Value;

        bar.IsEffectivelyVisible.Should().BeTrue();
        barTop.Should().Be(new Point(0, 0), "the bar starts at the window's top-left corner");
        bar.Bounds.Width.Should().BeApproximately(window.ClientSize.Width, 0.5, "the bar spans the whole window");
        bar.Bounds.Height.Should().BeLessThanOrEqualTo(36, "the bar is a thin strip");
        sidebarTop.Y.Should().BeApproximately(bar.Bounds.Height, 0.5, "the sidebar starts below the bar");

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_WhenNoUpdate_UpdateBarIsHiddenAndSidebarStartsAtTop()
    {
        var vm = CreateVm();
        var window = new MainWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var sidebar = window.GetVisualDescendants().OfType<Border>().First(b => b.Width == 220);

        FindUpdateBar(window).IsVisible.Should().BeFalse();
        sidebar.TranslatePoint(new Point(0, 0), window)!.Value.Y.Should().Be(0);

        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void MainWindow_UpdateBar_WhatsNewButtonShownOnlyWhenUpdateCarriesNotes(bool withNotes)
    {
        Rentier.Application.ReleaseNotes.ReleaseNotesEntry[] notes = withNotes
            ? [new(new Version(9, 9, 9), "- Nine", "- Devet")]
            : [];
        var vm = CreateVm(new UpdateCheckResult(true, "9.9.9", notes));
        var window = new MainWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var whatsNew = FindUpdateBar(window).GetVisualDescendants().OfType<Button>()
            .Single(b => ReferenceEquals(b.Command, vm.ShowUpdateReleaseNotesCommand));

        whatsNew.IsVisible.Should().Be(withNotes);

        window.Close();
    }
}
