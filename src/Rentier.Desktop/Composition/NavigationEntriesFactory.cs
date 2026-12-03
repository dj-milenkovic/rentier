using Avalonia.Media;
using ReactiveUI;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;

namespace Rentier.Desktop.Composition;

/// <summary>
/// Builds the sidebar: the four top-level pages, then the Settings group header followed by its
/// children. Every entry carries its <see cref="NavigationEntry.LabelKey"/>, so the shell can
/// relabel the sidebar when the culture changes without knowing which page is which.
/// </summary>
public sealed class NavigationEntriesFactory(
    ILocalizationService localization, MainPages pages, SettingsPages settings)
{
    public IReadOnlyList<NavigationEntry> Create()
    {
        var settingsGroup = new NavigationEntry(localization["Nav_Settings"], viewModel: null, Icon: NavIcon("NavSettingsIcon"))
        {
            LabelKey = "Nav_Settings",
            IsGroup = true,
            IsExpanded = true,
        };

        NavigationEntry[] children =
        [
            SettingsChild("Nav_Settings_Profile", settings.Profile, "NavProfileIcon"),
            SettingsChild("Nav_Settings_Holidays", settings.Holidays, "NavHolidaysIcon"),
            SettingsChild("Nav_Settings_Mailboxes", settings.Mailboxes, "NavMailboxesIcon"),
            SettingsChild("Nav_Settings_Importers", settings.Importers, "NavImportersIcon"),
            SettingsChild("Nav_Settings_Appearance", settings.Appearance, "NavLanguageIcon"),
            SettingsChild("Nav_Settings_Diagnostics", settings.Diagnostics, "NavDiagnosticsIcon"),
            SettingsChild("Nav_Settings_WhatsNew", settings.WhatsNew, "NavWhatsNewIcon"),
        ];
        settingsGroup.Children = children;

        return
        [
            Page("Nav_Dashboard", pages.Dashboard, "NavHomeIcon"),
            Page("Nav_Filings", pages.Filings, "NavFilingsIcon"),
            Page("Nav_Reports", pages.Reports, "NavReportsIcon"),
            Page("Nav_Sync", pages.Sync, "NavSyncIcon"),
            settingsGroup,
            .. children,
        ];

        NavigationEntry SettingsChild(string labelKey, ReactiveObject viewModel, string iconKey) =>
            new(localization[labelKey], viewModel, Icon: NavIcon(iconKey))
            {
                LabelKey = labelKey,
                IndentLevel = 1,
                ParentGroup = settingsGroup,
            };
    }

    private NavigationEntry Page(string labelKey, ReactiveObject viewModel, string iconKey) =>
        new(localization[labelKey], viewModel, Icon: NavIcon(iconKey)) { LabelKey = labelKey };

    private static StreamGeometry? NavIcon(string key)
    {
        try
        {
            if (Avalonia.Application.Current?.TryGetResource(key, Avalonia.Styling.ThemeVariant.Default, out var resource) == true)
                return resource as StreamGeometry;
        }
        catch (InvalidOperationException)
        {
            // Returns null when called from a non-UI thread (e.g., tests running alongside
            // Avalonia headless tests that have initialized Application.Current).
        }
        return null;
    }
}
