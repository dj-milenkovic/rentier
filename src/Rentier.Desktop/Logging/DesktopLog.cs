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

    [LoggerMessage(2003, LogLevel.Warning, "Startup holiday import failed ({Code}); retried at the next start")]
    public static partial void StartupHolidayImportFailed(this ILogger logger, string code);

    [LoggerMessage(2004, LogLevel.Error, "Startup holiday import failed unexpectedly")]
    public static partial void StartupHolidayImportCrashed(this ILogger logger, Exception exception);

    // ── Manual filing (3xxx) ─────────────────────────────────────────────────

    [LoggerMessage(3001, LogLevel.Warning, "Manual filing: taxpayer profile query failed ({Code})")]
    public static partial void ManualFilingProfileQueryFailed(this ILogger logger, string code);

    [LoggerMessage(3002, LogLevel.Error, "Manual filing: loading the taxpayer profile failed unexpectedly ({ExceptionType})")]
    public static partial void ManualFilingProfileLoadCrashed(this ILogger logger, string exceptionType);
}
