using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using ReactiveUI.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Logging;
using Rentier.Infrastructure;
using Rentier.Infrastructure.Updates;
using Serilog;
using Velopack;

namespace Rentier.Desktop;

[ExcludeFromCodeCoverage]
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke-test"))
            return RunSmokeTest();

        VelopackApp.Build().Run();

        if (args.Contains("--smoke-test-update"))
            return RunUpdateLayoutSmokeTest();

        if (AppPaths.IsRootDirectoryAvailable)
            StartFileLogging();

        try
        {
            return BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Log.Information("Application exiting");
            Log.CloseAndFlush();
        }
    }

    private static void StartFileLogging()
    {
        var rootDirectoryIsPrivate = TryEnsureRootDirectory(out var rootDirectoryFailure);

        var loggingSession = LoggingSession.Start(AppPaths.LogDirectory);
        GlobalExceptionLogging.Attach();
        LogStartupBanner();
        if (!rootDirectoryIsPrivate)
        {
            Log.Warning(rootDirectoryFailure,
                "Could not restrict the data folder to the current user; other local accounts may be able to read it");
        }
        SyncInstalledAppsEntry(loggingSession);
    }

    private static AppBuilder BuildAvaloniaApp()
    => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .UseReactiveUI(rx => rx.WithExceptionHandler(new GlobalExceptionLogging.ReactiveExceptionObserver()));

    /// <summary>
    /// Creates the data root owner-only. Never throws: Main runs before logging exists, and if
    /// the folder cannot be created App retries and shows the startup error dialog.
    /// Called only when the data root is available.
    /// </summary>
    private static bool TryEnsureRootDirectory(out Exception? failure)
    {
        failure = null;
        try
        {
            return AppPaths.EnsureRootDirectory();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failure = ex;
            return false;
        }
    }

    /// <summary>Environment facts useful for support. Deliberately no machine or user name.</summary>
    private static void LogStartupBanner()
    {
        var version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        Log.Information(
            "Rentier {Version} starting on {OS} ({Architecture}), .NET {Runtime}",
            version,
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture,
            Environment.Version);
    }


    /// <summary>
    /// After an in-app update, show the new version in Settings &gt; Apps (Windows installer
    /// installs only). Failures are logged inside and never stop the app.
    /// </summary>
    private static void SyncInstalledAppsEntry(LoggingSession loggingSession)
    {
        using var loggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(loggingSession.Logger);
        _ = InstalledAppsEntrySync.SyncThisInstall(
            new Microsoft.Extensions.Logging.Logger<InstalledAppsEntrySync>(loggerFactory));
    }


    private static int RunSmokeTest()
    {
        try
        {
            if (!AppPaths.IsRootDirectoryAvailable)
            {
                var reason = AppPaths.RootDirectoryFailure?.Message ?? "no usable folder was returned";
                Console.Error.WriteLine($"[SMOKE] FAILED: {AppPaths.RootDirectoryUnavailableMessage} ({reason})");
                return 1;
            }

            return Task.Run(SmokeTestAsync).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SMOKE] FAILED: {ex}");
            return 1;
        }
    }

    /// <summary>
    /// Fails when the update service would report "not installed" — the state in which every
    /// update check is skipped and the updater silently does nothing. Also fails when the update
    /// feed URL was not baked into the build (the service cannot be constructed).
    /// </summary>
    private static int RunUpdateLayoutSmokeTest()
    {
        try
        {
            using var updates = new VelopackUpdateService(NullLogger<VelopackUpdateService>.Instance);
            if (!updates.IsInstalled)
            {
                Console.Error.WriteLine(
                    "[SMOKE] FAILED: Velopack does not recognise this layout as installed; " +
                    "in-app updates would silently do nothing.");
                return 1;
            }

            Console.WriteLine("[SMOKE] Velopack layout recognised; in-app updates are enabled. Exiting 0.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SMOKE] FAILED: {ex}");
            return 1;
        }
    }

    /// <summary>
    /// Registers infrastructure services, applies all EF migrations, then exits.
    /// Uses a dedicated smoke DB path so it never touches a real user database.
    /// </summary>
    private static async Task<int> SmokeTestAsync()
    {
        var dbPath = AppPaths.SmokeDatabasePath;
        AppPaths.EnsureRootDirectory();

        var services = new ServiceCollection();

        var loggingSession = LoggingSession.CreateDisabled(AppPaths.LogDirectory);
        services.AddRentierLogging(loggingSession);
        services.AddInfrastructureServices(dbPath);
        services.AddDesktopServices();

        await using var provider = services.BuildServiceProvider(CompositionRoot.ServiceProviderOptions);
        await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

        Console.WriteLine("[SMOKE] All migrations applied. Artifact is functional. Exiting 0.");
        return 0;
    }
}
