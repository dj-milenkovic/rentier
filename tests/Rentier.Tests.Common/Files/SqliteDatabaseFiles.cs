namespace Rentier.Tests.Common.Files;

/// <summary>Cleanup for SQLite databases that tests create as temp files.</summary>
public static class SqliteDatabaseFiles
{
    /// <summary>
    /// Deletes the database file, its <c>-wal</c>/<c>-shm</c> companions and the <c>.migrating</c>
    /// lock file migrations leave next to it. Missing files are
    /// fine. Call it only after every connection to the file is closed: dispose connections
    /// opened with <c>Pooling=False</c>, or call <c>SqliteConnection.ClearAllPools()</c> after
    /// disposing pooled ones. A delete that still fails means a connection leaked, and the
    /// exception is left to surface rather than being retried away.
    /// </summary>
    public static void Delete(string dbPath)
    {
        foreach (var path in new[] { dbPath, $"{dbPath}-wal", $"{dbPath}-shm", $"{dbPath}.migrating" })
            File.Delete(path);
    }
}
