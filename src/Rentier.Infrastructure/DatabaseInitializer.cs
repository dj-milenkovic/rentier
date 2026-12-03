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
/// If a migration is interrupted (the app is killed or stopped in the debugger mid-migration)
/// that row is left behind and every later <c>MigrateAsync</c> waits for it forever. The timeout
/// turns that silent hang into a clear startup error, and skipping <c>MigrateAsync</c> when
/// nothing is pending means a leftover lock only matters when an update actually has to migrate.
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
    /// Migrations did not finish within the timeout, typically because an interrupted earlier
    /// migration left its lock behind.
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
            await db.Database.MigrateAsync(timeoutCts.Token);
        }
        // Only our timeout is translated; a caller's cancellation propagates unchanged.
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            _logger.MigrationTimedOut((int)_timeout.TotalSeconds, pending);
            throw new TimeoutException(
                $"Updating the Rentier database did not finish within {(int)_timeout.TotalSeconds} seconds. " +
                "This usually means an earlier update was interrupted (for example Rentier was closed or " +
                "stopped in the debugger while it was updating the database) and left a lock behind. " +
                "Close every other Rentier window and start Rentier again. If this keeps happening, delete " +
                "the rows in the __EFMigrationsLock table of the Rentier database, then start Rentier again.",
                ex);
        }

        _logger.MigrationCompleted(pending, stopwatch.ElapsedMilliseconds);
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
