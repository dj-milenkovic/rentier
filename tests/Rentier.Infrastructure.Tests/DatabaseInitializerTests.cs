using Rentier.Tests.Common.Files;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Tests.Migrations;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public sealed class DatabaseInitializerTests : IAsyncDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnection _connection;

    public DatabaseInitializerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rentier_init_{Guid.NewGuid():N}.db");
        _connection = new SqliteConnection($"Data Source={_dbPath};Pooling=False");
        _connection.Open();
    }

    private AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

    // ── Fresh-install ─────────────────────────────────────────────────────────

    [Fact]
    public async Task InitializeAsync_FreshDatabase_AppliesAllMigrationsWithoutError()
    {
        await using var ctx = CreateContext();
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        var pending = await ctx.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
        pending.Should().BeEmpty(because: "fresh install must leave no pending migrations");
    }

    [Fact]
    public async Task InitializeAsync_FreshDatabase_ProducesNonEmptyMigrationHistory()
    {
        await using var ctx = CreateContext();
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        var applied = await ctx.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken);
        applied.Should().NotBeEmpty(because: "at least one migration must be recorded on a fresh install");
    }

    [Fact]
    public async Task InitializeAsync_CalledTwice_IsIdempotent()
    {
        await using var ctx1 = CreateContext();
        await new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance).InitializeAsync(TestContext.Current.CancellationToken);

        await using var ctx2 = CreateContext();
        var act = async () =>
            await new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance).InitializeAsync(TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync(
            because: "MigrateAsync on an already-migrated database must be idempotent");
    }

    // ── Upgrade from baseline ─────────────────────────────────────────────────

    [Fact]
    public async Task InitializeAsync_FromMigration0010Baseline_CompletesAllPendingMigrations()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0010Async();
        var ctx = factory.OpenContext();
        await using (ctx)
        {
            var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance);

            await sut.InitializeAsync(TestContext.Current.CancellationToken);

            var pending = await ctx.Database.GetPendingMigrationsAsync(
                TestContext.Current.CancellationToken);
            pending.Should().BeEmpty(
                because: "upgrade from 0010 baseline must apply migrations 0012, 0013, 0014, and 0011");
        }
    }

    [Fact]
    public async Task InitializeAsync_FromMigration0014Baseline_CompletesAllPendingMigrations()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        var ctx = factory.OpenContext();
        await using (ctx)
        {
            var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance);

            await sut.InitializeAsync(TestContext.Current.CancellationToken);

            var pending = await ctx.Database.GetPendingMigrationsAsync(
                TestContext.Current.CancellationToken);
            pending.Should().BeEmpty(
                because: "upgrade from 0014 baseline must apply the out-of-sequence 0011 migration");
        }
    }

    // ── Interrupted migration (stale __EFMigrationsLock row) ──────────────────

    private static readonly TimeSpan SHORT_TIMEOUT = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Leaves the lock row an interrupted migration leaves behind: EF Core's SQLite provider
    /// takes the migration lock by inserting this row and only deletes it when it finishes.
    /// </summary>
    private static Task LeaveStaleMigrationLockAsync(AppDbContext ctx) =>
        ctx.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "__EFMigrationsLock" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK___EFMigrationsLock" PRIMARY KEY,
                "Timestamp" TEXT NOT NULL);
            INSERT INTO "__EFMigrationsLock" ("Id", "Timestamp") VALUES (1, '2026-11-19 21:55:00');
            """,
            TestContext.Current.CancellationToken);

    private static async Task<int> CountMigrationLockRowsAsync(AppDbContext ctx) =>
        await ctx.Database
            .SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM "__EFMigrationsLock" """)
            .SingleAsync(TestContext.Current.CancellationToken);

    /// <summary>
    /// What another running Rentier holds while it migrates the same database file.
    /// </summary>
    private static FileStream HoldMigrationFileLock(AppDbContext ctx) =>
        new(ctx.Database.GetDbConnection().DataSource + MigrationFileLock.SUFFIX,
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public async Task InitializeAsync_StaleLockWithPendingMigrations_RemovesLockAndMigrates()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await LeaveStaleMigrationLockAsync(ctx);
        var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance, SHORT_TIMEOUT);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        var pending = await ctx.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
        pending.Should().BeEmpty(because: "a lock left by an interrupted migration must not block the next update");
    }

    [Fact]
    public async Task InitializeAsync_StaleLockWithPendingMigrations_LeavesNoLockRow()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await LeaveStaleMigrationLockAsync(ctx);
        var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance, SHORT_TIMEOUT);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        (await CountMigrationLockRowsAsync(ctx)).Should().Be(0);
    }

    [Fact]
    public async Task InitializeAsync_StaleLockWithPendingMigrations_LogsTheRemovalAsWarning()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await LeaveStaleMigrationLockAsync(ctx);
        var logger = new CapturingLogger<DatabaseInitializer>();
        var sut = new DatabaseInitializer(factory, logger, SHORT_TIMEOUT);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("stale migration lock"));
    }

    [Fact]
    public async Task InitializeAsync_AnotherInstanceIsMigrating_ThrowsTimeoutInsteadOfHanging()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await using var otherInstance = HoldMigrationFileLock(ctx);
        var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance, SHORT_TIMEOUT);

        var act = () => sut.InitializeAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<TimeoutException>())
            .WithMessage("*other Rentier window*");
    }

    [Fact]
    public async Task InitializeAsync_AnotherInstanceIsMigrating_LogsTheTimeoutAsError()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await using var otherInstance = HoldMigrationFileLock(ctx);
        var logger = new CapturingLogger<DatabaseInitializer>();
        var sut = new DatabaseInitializer(factory, logger, SHORT_TIMEOUT);

        try { await sut.InitializeAsync(TestContext.Current.CancellationToken); }
        catch (TimeoutException) { /* asserted in the test above */ }

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("timed out"));
    }

    [Fact]
    public async Task InitializeAsync_AnotherInstanceIsMigrating_LeavesItsLockRowAlone()
    {
        // The row belongs to a live migration: removing it would let two processes migrate at once.
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        await LeaveStaleMigrationLockAsync(ctx);
        await using var otherInstance = HoldMigrationFileLock(ctx);
        var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance, SHORT_TIMEOUT);

        try { await sut.InitializeAsync(TestContext.Current.CancellationToken); }
        catch (TimeoutException) { /* expected: the other instance never finishes */ }

        (await CountMigrationLockRowsAsync(ctx)).Should().Be(1);
    }

    [Fact]
    public async Task InitializeAsync_AnotherInstanceFinishesMigrating_WaitsThenCompletes()
    {
        await using var factory = await MigrationBaselineFactory.CreateAtMigration0014Async();
        await using var ctx = factory.OpenContext();
        var otherInstance = HoldMigrationFileLock(ctx);
        var sut = new DatabaseInitializer(factory, NullLogger<DatabaseInitializer>.Instance, TimeSpan.FromSeconds(30));

        var initialize = sut.InitializeAsync(TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
        await otherInstance.DisposeAsync();
        await initialize;

        var pending = await ctx.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
        pending.Should().BeEmpty();
    }

    [Fact]
    public async Task InitializeAsync_StaleLockButDatabaseUpToDate_StartsWithoutWaitingForTheLock()
    {
        await using var ctx = CreateContext();
        await new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance)
            .InitializeAsync(TestContext.Current.CancellationToken);
        await LeaveStaleMigrationLockAsync(ctx);
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance, SHORT_TIMEOUT);

        var act = () => sut.InitializeAsync(TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync(because: "nothing is pending, so the leftover lock must not block startup");
    }

    [Fact]
    public async Task InitializeAsync_CallerCancels_PropagatesCancellationNotTimeout()
    {
        await using var ctx = CreateContext();
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => sut.InitializeAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ── Write-ahead logging (#190) ────────────────────────────────────────────

    private static async Task<string?> QueryJournalModeAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) as string;
    }

    [Fact]
    public async Task InitializeAsync_FreshDatabase_SetsJournalModeToWal()
    {
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        (await QueryJournalModeAsync(_connection)).Should().Be("wal");
    }

    [Fact]
    public async Task InitializeAsync_UpToDateDatabaseInRollbackJournalMode_SwitchesToWal()
    {
        await new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance)
            .InitializeAsync(TestContext.Current.CancellationToken);
        await using (var command = _connection.CreateCommand())
        {
            // An install from before WAL: migrated, but still in the default rollback-journal mode.
            command.CommandText = "PRAGMA journal_mode=DELETE;";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        (await QueryJournalModeAsync(_connection)).Should().Be("wal",
            because: "existing databases with no pending migrations must be switched too");
    }

    [Fact]
    public async Task InitializeAsync_FreshDatabase_WalPersistsForLaterConnections()
    {
        var sut = new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance);
        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        await using var later = new SqliteConnection($"Data Source={_dbPath};Pooling=False");
        await later.OpenAsync(TestContext.Current.CancellationToken);

        (await QueryJournalModeAsync(later)).Should().Be("wal",
            because: "the journal mode is stored in the database file, so each per-call context gets it");
    }

    [Fact]
    public async Task InitializeAsync_FreshDatabase_LogsNoWalWarning()
    {
        var logger = new CapturingLogger<DatabaseInitializer>();

        await new DatabaseInitializer(new TestDbContextFactory(_connection), logger)
            .InitializeAsync(TestContext.Current.CancellationToken);

        logger.Entries.Should().NotContain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task InitializeAsync_JournalModeCannotBeWal_LogsWarningAndStarts()
    {
        // An in-memory database cannot use WAL; SQLite keeps "memory" mode, like a file system
        // without shared-memory support would keep the rollback journal.
        await using var memory = new SqliteConnection("Data Source=:memory:");
        await memory.OpenAsync(TestContext.Current.CancellationToken);
        var logger = new CapturingLogger<DatabaseInitializer>();

        await new DatabaseInitializer(new TestDbContextFactory(memory), logger)
            .InitializeAsync(TestContext.Current.CancellationToken);

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("memory"));
    }

    // ── Diagnostics ───────────────────────────────────────────────────────────

    [Fact]
    public async Task InitializeAsync_FreshDatabase_LogsMigrationStartAndCompletion()
    {
        await using var ctx = CreateContext();
        var logger = new CapturingLogger<DatabaseInitializer>();

        await new DatabaseInitializer(new TestDbContextFactory(_connection), logger).InitializeAsync(TestContext.Current.CancellationToken);

        logger.Entries.Select(e => e.Message).Should().Satisfy(
            m => m.StartsWith("Migrating database:"),
            m => m.StartsWith("Database migrated:"));
    }

    [Fact]
    public async Task InitializeAsync_DatabaseUpToDate_LogsThatNothingWasApplied()
    {
        await using var ctx = CreateContext();
        await new DatabaseInitializer(new TestDbContextFactory(_connection), NullLogger<DatabaseInitializer>.Instance)
            .InitializeAsync(TestContext.Current.CancellationToken);
        var logger = new CapturingLogger<DatabaseInitializer>();

        await new DatabaseInitializer(new TestDbContextFactory(_connection), logger).InitializeAsync(TestContext.Current.CancellationToken);

        logger.AllMessages.Should().Contain("up to date");
    }

    // ── IAsyncDisposable ──────────────────────────────────────────────────────

    public async ValueTask DisposeAsync()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
        SqliteDatabaseFiles.Delete(_dbPath);
    }
}
