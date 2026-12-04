namespace Rentier.Desktop.ViewModels;

/// <summary>
/// The top-level sidebar pages the shell navigates between. Bundled so the composition root
/// resolves each page by constructor injection (checked by <c>ValidateOnBuild</c>) while
/// <c>NavigationEntriesFactory</c> stays within the 7-parameter limit (Sonar S107).
/// </summary>
public sealed record MainPages(
    DashboardViewModel Dashboard,
    FilingsViewModel Filings,
    ReportsViewModel Reports,
    SyncViewModel Sync);
