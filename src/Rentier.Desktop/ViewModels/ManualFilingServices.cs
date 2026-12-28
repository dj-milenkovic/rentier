using Microsoft.Extensions.Logging;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// Bundles the Desktop services <see cref="ManualFilingViewModel"/> depends on.
/// Keeps the ViewModel constructor within the 7-parameter limit (Sonar S107) without
/// hiding any dependency: every member is resolved from DI.
/// </summary>
public sealed record ManualFilingServices(
    IConfirmationService Confirmation,
    INavigationService Navigation,
    ILogger<ManualFilingViewModel> Logger);
