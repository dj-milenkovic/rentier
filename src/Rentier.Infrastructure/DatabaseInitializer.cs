using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.Logging;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure;

/// <summary>
/// Applies pending EF Core migrations at startup, bounded by a timeout, then switches the
/// database to write-ahead logging (WAL).
/// <para>
/// On SQLite, EF Core takes its migration lock by inserting a row into <c>__EFMigrationsLock</c>.
/// If a migration is interrupted (the app crashes, is killed or loses power mid-migration) that
/// row is left behind and every later <c>MigrateAsync</c> waits for it forever. So migrating first
/// takes a <see cref="MigrationFileLock"/>, which the operating system releases however a process
/// ends: while holding it, a lock row can only be a leftover, and it is removed. The file lock also
/// makes a second running Rentier wait for the first one's migration. The timeout bounds that wait,
/// and skipping all of it when nothing is pending keeps the usual start free of it.
/// </para>
/// <para>
/// WAL lets readers keep going while a write runs and shortens lock waits between the short-lived
/// contexts the repositories open per call, which matters once handler work runs in parallel off
/// the UI thread (#190). The journal mode is stored in the database file, so setting it once is
/// enough; it is reapplied every start because it costs nothing when already set. It runs after
/// migrations so it never competes with the migration lock. The <c>-wal</c>/<c>-shm</c> sidecar
/// files it creates sit next to the database and inherit the owner-only data folder.
/// </para>
/// </summary>
public sealed class DatabaseInitializer : IDatabaseInitializer
{
    /// <summary>
    /// Generous for a desktop SQLite database (real migrations take well under a second), short
    /// enough that a stuck lock fails visibly instead of leaving the user at a blank start.
    /// </summary>
    public static readonly TimeSpan DEFAULT_MIGRATION_TIMEOUT = TimeSpan.FromSeconds(60);

    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly ILogger<DatabaseInitializer> _logger;
    private readonly TimeSpan _timeout;

    public DatabaseInitializer(IDbContextFactory<AppDbContext> dbFactory, ILogger<DatabaseInitializer> logger)
        : this(dbFactory, logger, DEFAULT_MIGRATION_TIMEOUT) { }

    /// <summary>Test constructor: lets tests use a short timeout.</summary>
    internal DatabaseInitializer(
        IDbContextFactory<AppDbContext> dbFactory, ILogger<DatabaseInitializer> logger, TimeSpan timeout)
    {
        _dbFactory = dbFactory;
        _logger = logger;
        _timeout = timeout;
    }

    /// <exception cref="TimeoutException">
    /// Migrations did not finish within the timeout, typically because another running Rentier
    /// kept migrating the same database.
    /// </exception>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        await MigrateIfPendingAsync(db, ct);
        await EnableWriteAheadLoggingAsync(db, ct);
    }

    private async Task MigrateIfPendingAsync(AppDbContext db, CancellationToken ct)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
        if (pending == 0)
        {
            _logger.DatabaseUpToDate();
            return;
        }

        _logger.MigrationStarted(pending);
        var stopwatch = Stopwatch.StartNew();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_timeout);
        try
        {
            await using (await AcquireMigrationFileLockAsync(db, timeoutCts.Token))
            {
                await RemoveStaleMigrationLockAsync(db, timeoutCts.Token);
                await db.Database.MigrateAsync(timeoutCts.Token);
            }
        }
        // Only our timeout is translated; a caller's cancellation propagates unchanged.
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            _logger.MigrationTimedOut((int)_timeout.TotalSeconds, pending);
            throw new TimeoutException(
                $"Updating the Rentier database did not finish within {(int)_timeout.TotalSeconds} seconds. " +
                "Another Rentier window may be updating the same database. Close every other Rentier " +
                "window and start Rentier again.",
                ex);
        }

        _logger.MigrationCompleted(pending, stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Takes the database file's <see cref="MigrationFileLock"/>. Returns <see langword="null"/> for a
    /// database no other process can open (in memory), which needs no cross-process lock.
    /// </summary>
    private async Task<MigrationFileLock?> AcquireMigrationFileLockAsync(AppDbContext db, CancellationToken ct)
    {
        var path = db.Database.GetDbConnection().DataSource;
        if (string.IsNullOrEmpty(path) || path == ":memory:")
            return null;

        return await MigrationFileLock.AcquireAsync(path, _logger.MigrationWaitingForOtherInstance, ct);
    }

    /// <summary>
    /// Removes the <c>__EFMigrationsLock</c> row an interrupted migration left behind. Call it only
    /// while holding the <see cref="MigrationFileLock"/>: then no other process can be migrating.
    /// </summary>
    private async Task RemoveStaleMigrationLockAsync(AppDbContext db, CancellationToken ct)
    {
        // The table EF Core's SQLite provider creates for its lock (SqliteHistoryRepository); it
        // exists only once some migration ran with a lock-taking EF Core version.
        var tableExists = await db.Database
            .SqlQueryRaw<int>(
                """SELECT COUNT(*) AS "Value" FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock'""")
            .SingleAsync(ct) > 0;
        if (!tableExists)
            return;

        var removed = await db.Database.ExecuteSqlRawAsync("""DELETE FROM "__EFMigrationsLock";""", ct);
        if (removed > 0)
            _logger.StaleMigrationLockRemoved();
    }

    /// <summary>
    /// Sets <c>PRAGMA journal_mode=WAL</c>. Not fatal when it does not take: SQLite answers with the
    /// mode it kept (for example on a file system without shared-memory support, or while another
    /// process holds the database), and the app then runs in the default rollback-journal mode as
    /// before, so a warning is logged and startup continues.
    /// </summary>
    private async Task EnableWriteAheadLoggingAsync(AppDbContext db, CancellationToken ct)
    {
        string? mode;
        try
        {
            var connection = db.Database.GetDbConnection();
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=WAL;";
                mode = await command.ExecuteScalarAsync(ct) as string;
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        catch (DbException ex)
        {
            _logger.WriteAheadLoggingFailed(ex);
            return;
        }

        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
        {
            _logger.WriteAheadLoggingNotEnabled(mode ?? "unknown");
        }
    }
}
