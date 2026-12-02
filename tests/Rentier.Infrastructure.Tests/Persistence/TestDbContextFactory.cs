using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Tests.Persistence;

/// <summary>
/// Opens a fresh <see cref="AppDbContext"/> per call over one kept-open SQLite connection, so
/// every context a repository creates sees the same <c>:memory:</c> database. Mirrors the
/// production <c>IDbContextFactory</c> registration: callers own and dispose each context.
/// </summary>
internal sealed class TestDbContextFactory : IDbContextFactory<AppDbContext>
{
    private readonly DbContextOptions<AppDbContext> _options;

    public TestDbContextFactory(SqliteConnection connection)
        : this(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options)
    {
    }

    /// <summary>For options that carry more than the connection, such as a SQL-capturing interceptor.</summary>
    public TestDbContextFactory(DbContextOptions<AppDbContext> options) => _options = options;

    public AppDbContext CreateDbContext() => new(_options);
}
