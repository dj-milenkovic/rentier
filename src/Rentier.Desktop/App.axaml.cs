using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Logging;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Infrastructure;

namespace Rentier.Desktop;

/// <summary>
/// Application bootstrap and DI composition root: wires Infrastructure
/// (AddInfrastructureServices) and Desktop/Application services
/// (CompositionRoot.AddDesktopServices) into one container.
/// </summary>
public partial class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // One localizer for the whole session. Views bind to the "Localizer" resource when they are
        // built, and the main window is now built before startup has read the saved language, so DI
        // hands out this same instance. English until the saved language (default sr-Latn) is read.
        var localizer = new LocalizationService();
        localizer.SetCulture("en");
        Resources["Localizer"] = localizer;

        // Headless tests run this App without a desktop lifetime: no window and no database there.
        // MainWindowStartup.Open never faults: a failure is shown in the window and logged. Nor
        // can the app be closed mid-startup: the window holds a close until migrations are done.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            _ = MainWindowStartup.Open(desktop, () => InitializeAsync(localizer));

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Builds the container, applies the theme, prepares the database and reads the saved
    /// preferences, then returns the main window's ViewModel. Everything before the first await
    /// runs synchronously inside <see cref="OnFrameworkInitializationCompleted"/>, so the theme is
    /// applied before the window is first shown.
    /// </summary>
    private static async Task<MainWindowViewModel> InitializeAsync(LocalizationService localizer)
    {
        var total = Stopwatch.StartNew();
        var phase = Stopwatch.StartNew();

        AppPaths.EnsureRootDirectory();
        var services = new ServiceCollection();

        // Logging first, so every ILogger<T> below resolves to the file logger. When no
        // session was started (headless tests) it is a disabled session that writes nowhere.
        var loggingSession = LoggingSession.Current ?? LoggingSession.CreateDisabled(AppPaths.LogDirectory);
        services.AddRentierLogging(loggingSession);

        // Composition root: Infrastructure is wired explicitly, so a missing or renamed
        // registration entry point is a compile error rather than a startup failure.
        services.AddInfrastructureServices(AppPaths.DatabasePath);
        services.AddSingleton<ILocalizationService>(localizer);
        services.AddDesktopServices();
        var provider = services.BuildServiceProvider(CompositionRoot.ServiceProviderOptions);
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

        // The theme is kept in a settings file, not the database, so it can be applied right away.
        var themeService = provider.GetRequiredService<IThemeService>();
        Services.ThemeService.ApplyOnStartup(themeService.GetPreference());
        logger.StartupPhaseCompleted("services", phase.ElapsedMilliseconds);

        // Database work runs off the UI thread: SQLite's async calls complete synchronously,
        // so awaiting them here would freeze the window and its progress bar.
        var preferences = await BackgroundWork.RunAsync(
            () => PrepareDatabaseAsync(provider, logger), CancellationToken.None);

        phase.Restart();
        localizer.SetCulture(preferences.Language ?? "sr-Latn");
        provider.GetRequiredService<RegionFormatService>()
            .Apply(RegionFormatService.FromCode(preferences.RegionFormat));

        // Restore the Debug-logging toggle. It lives in the database, so startup up to this
        // point logs at Information; the switch takes effect immediately from here on.
        provider.GetRequiredService<IDiagnosticsService>().SetDebugLogging(preferences.DebugLogging);

        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();
        logger.StartupPhaseCompleted("window", phase.ElapsedMilliseconds);
        logger.StartupCompleted(total.ElapsedMilliseconds);
        return mainViewModel;
    }

    private static async Task<StartupPreferences> PrepareDatabaseAsync(IServiceProvider provider, ILogger logger)
    {
        var phase = Stopwatch.StartNew();

        // Apply EF migrations via the abstraction — Desktop no longer references AppDbContext
        await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();
        logger.StartupPhaseCompleted("database", phase.ElapsedMilliseconds);

        // Import this and next year's holidays from the web. Not awaited: an offline start must not
        // hold up the window. A failure is retried at the next start, and a calculation imports any
        // year it needs (and is blocked while that fails).
        _ = ImportHolidaysAsync(provider, logger);

        phase.Restart();
        var getPreference = provider.GetRequiredService<
            IQueryHandler<GetUserPreferenceQuery, Result<string?, Error>>>();
        var language = await getPreference.HandleAsync(new GetUserPreferenceQuery(UserPreferenceKeys.LANGUAGE));
        var debugLogging = await getPreference.HandleAsync(new GetUserPreferenceQuery(UserPreferenceKeys.DEBUG_LOGGING));
        var regionFormat = await getPreference.HandleAsync(new GetUserPreferenceQuery(UserPreferenceKeys.REGION_FORMAT));
        logger.StartupPhaseCompleted("preferences", phase.ElapsedMilliseconds);

        return new StartupPreferences(
            language.IsSuccess ? language.Value : null,
            debugLogging.IsSuccess && debugLogging.Value == "true",
            regionFormat.IsSuccess ? regionFormat.Value : null);
    }

    /// <summary>Runs the startup holiday import. Never faults: a failure is only logged.</summary>
    private static async Task ImportHolidaysAsync(IServiceProvider provider, ILogger logger)
    {
        try
        {
            var handler = provider.GetRequiredService<
                ICommandHandler<EnsureHolidaysImportedCommand, Result<VoidResult, Error>>>();
            var result = await handler.HandleAsync(new EnsureHolidaysImportedCommand());
            if (!result.IsSuccess)
                logger.StartupHolidayImportFailed(result.Error.Code);
        }
        // Fire-and-forget boundary: nothing observes this task, so an unexpected failure (e.g. a
        // storage error) is logged here instead of becoming an unobserved task exception.
        catch (Exception ex)
        {
            logger.StartupHolidayImportCrashed(ex);
        }
    }

    private sealed record StartupPreferences(string? Language, bool DebugLogging, string? RegionFormat);
}
