using Microsoft.Extensions.Logging;

namespace Rentier.Desktop.Logging;

/// <summary>
/// Source-generated log messages for Desktop services that log through
/// <see cref="ILogger"/>. Generated methods check <see cref="ILogger.IsEnabled"/> first.
/// </summary>
internal static partial class DesktopLog
{
    [LoggerMessage(1001, LogLevel.Warning, "Could not open the log folder")]
    public static partial void LogFolderOpenFailed(this ILogger logger, Exception exception);

    // ── Startup (2xxx) ───────────────────────────────────────────────────────

    [LoggerMessage(2001, LogLevel.Information, "Startup phase {Phase} took {ElapsedMs} ms")]
    public static partial void StartupPhaseCompleted(this ILogger logger, string phase, long elapsedMs);

    [LoggerMessage(2002, LogLevel.Information, "Startup finished in {ElapsedMs} ms")]
    public static partial void StartupCompleted(this ILogger logger, long elapsedMs);
}
