using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;

namespace Rentier.Desktop.Composition;

/// <summary>
/// Opens the main window at once, in its loading state, and finishes startup behind it (#192).
/// </summary>
/// <remarks>
/// The desktop lifetime shows <see cref="IClassicDesktopStyleApplicationLifetime.MainWindow"/> once,
/// right after <c>OnFrameworkInitializationCompleted</c> returns, and ignores a window assigned after
/// that. So the window must be assigned synchronously; when startup really waits on I/O (as the
/// Linux keyring connect did), assigning it later leaves the app running with no window at all.
/// </remarks>
internal static class MainWindowStartup
{
    /// <summary>
    /// Assigns a new <see cref="MainWindow"/> as the lifetime's main window before returning, then
    /// runs <paramref name="initializeAsync"/>. Whatever runs before its first real await (the theme,
    /// for instance) still applies before the window is first shown.
    /// </summary>
    /// <returns>
    /// The rest of startup: the window gets the ViewModel <paramref name="initializeAsync"/> returns,
    /// or shows the error. A request to close the window until then is held and carried out once
    /// startup has finished. It never faults.
    /// </returns>
    internal static Task Open(
        IClassicDesktopStyleApplicationLifetime desktop,
        Func<Task<MainWindowViewModel>> initializeAsync)
    {
        var window = new MainWindow();
        desktop.MainWindow = window;
        return CompleteAsync(window, initializeAsync);
    }

    private static async Task CompleteAsync(
        MainWindow window, Func<Task<MainWindowViewModel>> initializeAsync)
    {
        // Closing the window while startup runs would end the process mid-migration. On SQLite,
        // EF Core's migration lock is a row in __EFMigrationsLock that only the migrating process
        // removes, and the next launch waits for it forever. So hold the close (the window's X,
        // Cmd+Q and an OS log-off all ask the window first) and close once startup has finished.
        var closeRequested = false;
        void HoldCloseUntilStarted(object? sender, WindowClosingEventArgs e)
        {
            e.Cancel = true;
            closeRequested = true;
        }

        window.Closing += HoldCloseUntilStarted;
        try
        {
            var viewModel = await initializeAsync();
            if (!closeRequested)
                window.DataContext = viewModel;
        }
        // Startup boundary: whatever failed, the user gets an explanation in the open window
        // instead of a window stuck on its loading state.
        catch (Exception ex)
        {
            Serilog.Log.Fatal(ex, "Startup failed");
            window.Content = new TextBlock
            {
                Text = $"Rentier failed to start:\n\n{ex.Message}\n\nDetails were written to the log folder:\n{AppPaths.LogDirectory}",
                Margin = new Avalonia.Thickness(16),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
        }
        finally
        {
            window.Closing -= HoldCloseUntilStarted;
            if (closeRequested)
                window.Close();
        }
    }
}
