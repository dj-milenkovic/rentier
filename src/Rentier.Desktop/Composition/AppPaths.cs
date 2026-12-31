namespace Rentier.Desktop.Composition;

/// <summary>
/// Per-user data locations, defined once so the app, the smoke test and logging agree.
/// Everything lives under the platform's local application data folder (<c>%LOCALAPPDATA%\Rentier</c>
/// on Windows, <c>$XDG_DATA_HOME/Rentier</c> or <c>~/.local/share/Rentier</c> on Linux). If that folder
/// cannot be resolved there is no fallback to a relative path: the path getters throw instead.
/// On Linux/macOS the root is restricted to the current user, see <see cref="EnsureRootDirectory"/>.
/// </summary>
internal static class AppPaths
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    internal const string RootDirectoryUnavailableMessage =
        "Rentier could not find or create its data folder, so it has not stored anything. " +
        "On Linux this folder is in $XDG_DATA_HOME or ~/.local/share. Check that your home folder " +
        "exists and that you can write to it, then start Rentier again.";

    /// <summary>Outcome of resolving the data root: a fully qualified folder, or null with the cause (if any).</summary>
    internal sealed record DataRootResolution(string? RootDirectory, Exception? Failure);

    private static readonly DataRootResolution Root = ResolveRootDirectory(() =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create));

    /// <summary>False when the data root could not be resolved; every path getter then throws.</summary>
    public static bool IsRootDirectoryAvailable => Root.RootDirectory is not null;

    /// <summary>Why resolution failed, if it threw; null when it returned an empty or relative path.</summary>
    internal static Exception? RootDirectoryFailure => Root.Failure;

    /// <exception cref="InvalidOperationException">The data root is unavailable (message: <see cref="RootDirectoryUnavailableMessage"/>).</exception>
    public static string RootDirectory => Root.RootDirectory
        ?? throw new InvalidOperationException(RootDirectoryUnavailableMessage, Root.Failure);

    public static string DatabasePath => Path.Combine(RootDirectory, "rentier.db");

    /// <summary>Isolated database for <c>--smoke-test</c>, so it never touches a real user database.</summary>
    public static string SmokeDatabasePath => Path.Combine(RootDirectory, "rentier-smoke.db");

    public static string LogDirectory => Path.Combine(RootDirectory, "logs");

    /// <summary>Never throws for I/O: a folder that cannot be created becomes an unavailable root.</summary>
    internal static DataRootResolution ResolveRootDirectory(Func<string> getLocalApplicationData)
    {
        string folder;
        try
        {
            folder = getLocalApplicationData();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DataRootResolution(null, ex);
        }

        return !string.IsNullOrEmpty(folder) && Path.IsPathFullyQualified(folder)
            ? new DataRootResolution(Path.Combine(folder, "Rentier"), null)
            : new DataRootResolution(null, null);
    }

    /// <summary>
    /// Creates <see cref="RootDirectory"/> and, on Linux/macOS, restricts it to the current user (0700).
    /// Returns <c>false</c> if the restriction could not be applied (the app still starts).
    /// Throws <see cref="InvalidOperationException"/> when the data root is unavailable (see <see cref="IsRootDirectoryAvailable"/>).
    /// </summary>
    /// <remarks>
    /// Without this the folder gets the process umask (typically 0755), leaving the database,
    /// its -wal/-shm sidecars, settings and logs readable by other local accounts. A 0700
    /// directory protects everything inside it, so individual files are deliberately not chmod-ed.
    /// </remarks>
    public static bool EnsureRootDirectory() => EnsurePrivateDirectory(RootDirectory);

    /// <summary>Testable core of <see cref="EnsureRootDirectory"/>; creation failures propagate.</summary>
    internal static bool EnsurePrivateDirectory(string path) => EnsurePrivateDirectory(path, useWindowsAcls: false);

    /// <param name="path">Folder to create.</param>
    /// <param name="useWindowsAcls">
    /// Forces the Windows path so tests can cover it on any OS. Windows itself always takes it; that
    /// check also lets the platform analyzer (CA1416) accept the Unix-only calls below.
    /// </param>
    internal static bool EnsurePrivateDirectory(string path, bool useWindowsAcls)
    {
        if (useWindowsAcls || OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return true;
        }

        Directory.CreateDirectory(path, OwnerOnly);

        return TryRestrictToOwner(path, File.SetUnixFileMode);
    }

    /// <summary>
    /// Applies owner-only (0700) via <paramref name="setMode"/>. Fails open: returns <c>false</c> on
    /// exFAT/network mounts or a folder owned by another user, so startup is never blocked.
    /// </summary>
    internal static bool TryRestrictToOwner(string path, Action<string, UnixFileMode> setMode)
    {
        try
        {
            setMode(path, OwnerOnly);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
