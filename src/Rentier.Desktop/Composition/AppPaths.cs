namespace Rentier.Desktop.Composition;

/// <summary>
/// Per-user data locations, defined once so the app, the smoke test and logging agree.
/// Everything lives under <c>%LOCALAPPDATA%\Rentier</c> (or the platform equivalent).
/// On Linux/macOS that root is restricted to the current user, see <see cref="EnsureRootDirectory"/>.
/// </summary>
internal static class AppPaths
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static string RootDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rentier");

    public static string DatabasePath { get; } = Path.Combine(RootDirectory, "rentier.db");

    /// <summary>Isolated database for <c>--smoke-test</c>, so it never touches a real user database.</summary>
    public static string SmokeDatabasePath { get; } = Path.Combine(RootDirectory, "rentier-smoke.db");

    public static string LogDirectory { get; } = Path.Combine(RootDirectory, "logs");

    /// <summary>
    /// Creates <see cref="RootDirectory"/> and, on Linux/macOS, restricts it to the current user (0700).
    /// Returns <c>false</c> if the restriction could not be applied (the app still starts).
    /// </summary>
    /// <remarks>
    /// Without this the folder gets the process umask (typically 0755), leaving the database,
    /// its -wal/-shm sidecars, settings and logs readable by other local accounts. A 0700
    /// directory protects everything inside it, so individual files are deliberately not chmod-ed.
    /// </remarks>
    public static bool EnsureRootDirectory() => EnsurePrivateDirectory(RootDirectory);

    /// <summary>Testable core of <see cref="EnsureRootDirectory"/>; creation failures propagate.</summary>
    internal static bool EnsurePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Per-user LocalAppData ACLs already restrict access.
            Directory.CreateDirectory(path);
            return true;
        }

        // Created owner-only from the start, so a new install has no world-readable window.
        Directory.CreateDirectory(path, OwnerOnly);

        // CreateDirectory leaves an existing folder untouched, so tighten installs that predate this.
        // Hardening fails open (exFAT/network mounts, folder owned by another user): never block startup.
        try
        {
            File.SetUnixFileMode(path, OwnerOnly);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
