using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Logging;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Rentier.Infrastructure;

namespace Rentier.Desktop;

/// <summary>
/// Application bootstrap and DI composition root: wires Infrastructure
/// (AddInfrastructureServicesAsync) and Desktop/Application services
/// (CompositionRoot.AddDesktopServices) into one container.
/// </summary>
public partial class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        var fallbackLocalizer = new LocalizationService();
        fallbackLocalizer.SetCulture("en");
        Avalonia.Application.Current!.Resources["Localizer"] = fallbackLocalizer;

        try
        {
            var dbPath = AppPaths.DatabasePath;
            System.IO.Directory.CreateDirectory(AppPaths.RootDirectory);

            var services = new ServiceCollection();

            var loggingSession = LoggingSession.Current ?? LoggingSession.CreateDisabled(AppPaths.LogDirectory);
            services.AddRentierLogging(loggingSession);

            using (var startupLoggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(loggingSession.Logger))
            {
                await services.AddInfrastructureServicesAsync(
                    dbPath, startupLoggerFactory.CreateLogger("Startup"));
            }

            services.AddDesktopServices();
            var provider = services.BuildServiceProvider();

            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

            var seedHandler = provider.GetRequiredService<
                ICommandHandler<EnsureHolidaysSeededCommand, Result<bool, Error>>>();
            await seedHandler.HandleAsync(new EnsureHolidaysSeededCommand());

            var themeService = provider.GetRequiredService<IThemeService>();
            Services.ThemeService.ApplyOnStartup(themeService.GetPreference());

            var localizationService = provider.GetRequiredService<ILocalizationService>();
            var getLangHandler = provider.GetRequiredService<
                IQueryHandler<GetUserPreferenceQuery, Result<string?, Error>>>();
            var langResult = await getLangHandler.HandleAsync(new GetUserPreferenceQuery(UserPreferenceKeys.LANGUAGE));
            var savedLang = langResult.IsSuccess ? langResult.Value : null;
            localizationService.SetCulture(savedLang ?? "sr-Latn");

            var debugResult = await getLangHandler.HandleAsync(new GetUserPreferenceQuery(UserPreferenceKeys.DEBUG_LOGGING));
            provider.GetRequiredService<IDiagnosticsService>()
                .SetDebugLogging(debugResult.IsSuccess && debugResult.Value == "true");

            Avalonia.Application.Current!.Resources["Localizer"] = localizationService;

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mainVm = provider.GetRequiredService<MainWindowViewModel>();
                desktop.MainWindow = new MainWindow(mainVm);
            }

            base.OnFrameworkInitializationCompleted();
        }
        catch (Exception ex)
        {
            Serilog.Log.Fatal(ex, "Startup failed");

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var errorWindow = new Avalonia.Controls.Window
                {
                    Title = "Startup Error",
                    Content = new Avalonia.Controls.TextBlock
                    {
                        Text = $"Rentier failed to start:\n\n{ex.Message}\n\nDetails were written to the log folder:\n{AppPaths.LogDirectory}",
                        Margin = new Avalonia.Thickness(16),
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap
                    },
                    Width = 480,
                    Height = 260
                };
                desktop.MainWindow = errorWindow;
            }
        }
    }
}

