using FluentAssertions;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests.Desktop.Composition;

[Collection("MainWindowViewModelTests")]
public class NavigationEntriesFactoryTests
{
    private static readonly NavigationService Navigation = new();

    private static (IReadOnlyList<NavigationEntry> Entries, MainPages Pages, SettingsPages Settings) Create()
    {
        var pages = ShellTestPages.MainPages(Navigation);
        var settings = ShellTestPages.SettingsPages();
        var entries = new NavigationEntriesFactory(ShellTestPages.Localization(), pages, settings).Create();
        return (entries, pages, settings);
    }

    [Fact]
    public void Create_Always_OrdersTopLevelPagesThenSettingsGroupThenItsChildren()
    {
        var (entries, _, _) = Create();

        entries.Select(e => e.LabelKey).Should().Equal(
            "Nav_Dashboard", "Nav_Filings", "Nav_Reports", "Nav_Sync",
            "Nav_Settings",
            "Nav_Settings_Profile", "Nav_Settings_Holidays", "Nav_Settings_Mailboxes", "Nav_Settings_Importers",
            "Nav_Settings_Appearance", "Nav_Settings_Diagnostics", "Nav_Settings_WhatsNew");
    }

    [Fact]
    public void Create_Always_ShowsEachGivenPageInSidebarOrder()
    {
        var (entries, pages, settings) = Create();

        entries.Select(e => e.ViewModel).Should().Equal(
            pages.Dashboard, pages.Filings, pages.Reports, pages.Sync,
            null,
            settings.Profile, settings.Holidays, settings.Mailboxes, settings.Importers,
            settings.Appearance, settings.Diagnostics, settings.WhatsNew);
    }

    [Fact]
    public void Create_Always_LabelsEachEntryFromItsLocalizationKey()
    {
        var (entries, _, _) = Create();

        entries.Select(e => e.Label).Should().Equal(
            "Dashboard", "Filings", "Reports", "Sync",
            "Settings",
            "Profile", "Holidays", "Mailboxes", "Importers", "Appearance", "Diagnostics", "What's new");
    }

    [Fact]
    public void Create_SettingsGroup_OwnsTheSettingsChildren()
    {
        var (entries, _, _) = Create();
        var group = entries.Single(e => e.IsGroup);

        group.Children.Should().Equal(entries.Where(e => e.ParentGroup == group));
    }
}
