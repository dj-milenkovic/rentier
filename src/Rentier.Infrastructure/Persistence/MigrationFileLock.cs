namespace Rentier.Infrastructure.Persistence;

/// <summary>
/// A cross-process lock that Rentier holds while it migrates a database file: an exclusive handle on
/// a sidecar file next to it. Unlike EF Core's SQLite migration lock (a row in
/// <c>__EFMigrationsLock</c>), the operating system releases it when the process ends, however it
/// ends. So whoever holds it knows that a lock row still in the database was left by an interrupted
/// migration, not taken by another running Rentier.
/// </summary>
/// <remarks>
/// <see cref="FileShare.None"/> is exclusive between processes on every platform: Windows enforces
/// the share mode, and .NET on Linux and macOS takes an advisory <c>flock</c>, which every Rentier
/// process honours. The sidecar file is never deleted: deleting it while another process waits to
/// open it would hand the two of them different files, and so two locks.
/// </remarks>
internal sealed class MigrationFileLock : IAsyncDisposable
{
    /// <summary>Appended to the database path to name the sidecar file.</summary>
    internal const string SUFFIX = ".migrating";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly FileStream _handle;

    private MigrationFileLock(FileStream handle) => _handle = handle;

    /// <summary>
    /// Takes the lock for <paramref name="databasePath"/>, waiting while another process holds it.
    /// </summary>
    /// <param name="onWaiting">Called once, if the lock is held by another process.</param>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled while waiting.</exception>
    public static async Task<MigrationFileLock> AcquireAsync(
        string databasePath, Action onWaiting, CancellationToken ct)
    {
        var path = databasePath + SUFFIX;
        var waiting = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new MigrationFileLock(
                    new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            // Held by another process. Other failures (no access to the folder) surface as
            // UnauthorizedAccessException or DirectoryNotFoundException, which are not retried.
            catch (IOException ex) when (ex is not DirectoryNotFoundException and not PathTooLongException)
            {
                if (!waiting)
                {
                    waiting = true;
                    onWaiting();
                }

                await Task.Delay(RetryDelay, ct).ConfigureAwait(false);
            }
        }
    }

    public ValueTask DisposeAsync() => _handle.DisposeAsync();
}
