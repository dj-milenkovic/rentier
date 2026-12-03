namespace Rentier.Desktop.ViewModels;

/// <summary>
/// Everything <see cref="MainWindowViewModel"/> navigates between: the sidebar
/// <paramref name="Entries"/> (built by <c>NavigationEntriesFactory</c> in the composition root) and
/// a factory for the Manual Filing sub-page, which opens as a fresh form on every request.
/// The shell never constructs a page itself, so a page's dependencies are checked when the
/// container is built, and shell tests can pass stub pages.
/// </summary>
public sealed record ShellNavigation(
    IReadOnlyList<NavigationEntry> Entries,
    Func<ManualFilingViewModel> CreateManualFiling);
