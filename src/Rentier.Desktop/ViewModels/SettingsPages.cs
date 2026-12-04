namespace Rentier.Desktop.ViewModels;

/// <summary>
/// The pages under the sidebar's Settings group, in sidebar order. Bundled for the same reason as
/// <see cref="MainPages"/>.
/// </summary>
public sealed record SettingsPages(
    ProfileSettingsViewModel Profile,
    HolidaySettingsViewModel Holidays,
    MailboxSettingsViewModel Mailboxes,
    ImporterSettingsViewModel Importers,
    AppearanceSettingsViewModel Appearance,
    DiagnosticsSettingsViewModel Diagnostics,
    WhatsNewSettingsViewModel WhatsNew);
