using System.Data.Common;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Files;
using Xunit;

namespace Rentier.Infrastructure.Tests.Repositories;

[Trait("Category", "Integration")]
public sealed class FilingRepositoryPaymentNotesTests : IAsyncLifetime
{
    private const string INVALID = "Isplata\u000Bdividende";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private TestDbContextFactory _factory = null!;
    private FilingRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync(TestContext.Current.CancellationToken);
        _factory = new TestDbContextFactory(_connection);
        await using var db = _factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        _repository = new FilingRepository(_factory);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private static Filing MakeFiling(Guid profileId, string? notes)
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "AAPL", new DateOnly(2024, 1, 15), 2821.04m, 282.10m, 423.16m, 141.06m),
            profileId, new DateOnly(2024, 2, 14),
            new FilingProvenance(
                ExchangeRateSourceDate: new DateOnly(2024, 1, 15),
                ExchangeRateSourceType: ExchangeRateSourceType.Exact,
                Ticker: "AAPL",
                PaymentNotes: notes,
                IncomeCurrency: "USD"));
        filing.AdvanceStatus(FilingStatus.Filed);
        return filing;
    }

    private async Task<Filing> SeedAsync(string? notes)
    {
        var profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");
        await using var db = _factory.CreateDbContext();
        db.TaxpayerProfiles.Add(profile);
        var filing = MakeFiling(profile.Id, notes);
        db.Filings.Add(filing);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return filing;
    }

    private async Task<Filing> LoadAsync(Guid id) =>
        (await _repository.GetByIdAsync(id, TestContext.Current.CancellationToken))!;

    private Dictionary<string, object?> AllColumnsButNotes(Filing filing)
    {
        using var db = _factory.CreateDbContext();
        return db.Model.FindEntityType(typeof(Filing))!.GetProperties()
            .Where(p => p.Name != nameof(Filing.PaymentNotes))
            .ToDictionary(p => p.Name, p => p.GetGetter().GetClrValue(filing));
    }

    private Task<bool> TryUpdateAsync(Filing filing, string? notes)
    {
        var expectedNotes = filing.PaymentNotes;
        filing.EditPaymentNotes(notes);
        return _repository.TryUpdatePaymentNotesAsync(
            filing, filing.Status, expectedNotes, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_Unchanged_WritesOnlyNotes()
    {
        var seeded = await SeedAsync(INVALID);
        var stale = await LoadAsync(seeded.Id);
        var other = await LoadAsync(seeded.Id);
        other.SetPaymentReference("97-123");
        await _repository.UpdateAsync(other, TestContext.Current.CancellationToken);
        var before = AllColumnsButNotes(await LoadAsync(seeded.Id));

        var updated = await TryUpdateAsync(stale, "Isplata dividende");

        var after = await LoadAsync(seeded.Id);
        updated.Should().BeTrue();
        after.PaymentNotes.Should().Be("Isplata dividende");
        AllColumnsButNotes(after).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_StatusChangedByAnotherContext_ReturnsFalseAndKeepsRow()
    {
        var seeded = await SeedAsync(INVALID);
        var stale = await LoadAsync(seeded.Id);
        var other = await LoadAsync(seeded.Id);
        other.AdvanceStatus(FilingStatus.Paid);
        await _repository.UpdateAsync(other, TestContext.Current.CancellationToken);

        var updated = await TryUpdateAsync(stale, "Isplata dividende");

        var after = await LoadAsync(seeded.Id);
        updated.Should().BeFalse();
        after.Status.Should().Be(FilingStatus.Paid);
        after.PaymentNotes.Should().Be(INVALID);
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_NotesChangedByAnotherContext_ReturnsFalse()
    {
        var seeded = await SeedAsync(INVALID);
        var stale = await LoadAsync(seeded.Id);
        await TryUpdateAsync(await LoadAsync(seeded.Id), "First");

        var updated = await TryUpdateAsync(stale, "Second");

        updated.Should().BeFalse();
        (await LoadAsync(seeded.Id)).PaymentNotes.Should().Be("First");
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_FilingDeleted_ReturnsFalse()
    {
        var seeded = await SeedAsync(INVALID);
        var stale = await LoadAsync(seeded.Id);
        await _repository.DeleteAsync(seeded.Id, TestContext.Current.CancellationToken);

        var updated = await TryUpdateAsync(stale, "Isplata dividende");

        updated.Should().BeFalse();
        (await _repository.GetByIdAsync(seeded.Id, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Isplata dividende")]
    public async Task TryUpdatePaymentNotesAsync_StoredNotesInvalid_CanBeReplaced(string? notes)
    {
        var seeded = await SeedAsync(INVALID);

        var updated = await TryUpdateAsync(await LoadAsync(seeded.Id), notes);

        updated.Should().BeTrue();
        (await LoadAsync(seeded.Id)).PaymentNotes.Should().Be(notes);
    }

    [Theory]
    [InlineData(0x0000)]
    [InlineData(0x001F)]
    [InlineData(0xFFFE)]
    [InlineData(0xFFFF)]
    public async Task TryUpdatePaymentNotesAsync_EachStoredInvalidCharacterReloaded_StaysRepairable(int codeUnit)
    {
        var seeded = await SeedAsync($"Isplata{(char)codeUnit}dividende");

        var updated = await TryUpdateAsync(await LoadAsync(seeded.Id), "Isplata dividende");

        updated.Should().BeTrue();
        (await LoadAsync(seeded.Id)).PaymentNotes.Should().Be("Isplata dividende");
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_InUnitOfWork_Throws()
    {
        var seeded = await SeedAsync(INVALID);
        await using var shared = _factory.CreateDbContext();
        var staging = FilingRepository.ForUnitOfWork(shared);

        var act = () => staging.TryUpdatePaymentNotesAsync(
            seeded, FilingStatus.Filed, INVALID, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TryUpdatePaymentNotesAsync_AnotherWriterAfterTransactionStart_IsLockedOut()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rentier_notes_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path}";
        var probe = new WriteLockProbe(connectionString);
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
            var profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");
            var filing = MakeFiling(profile.Id, INVALID);
            await using (var db = new AppDbContext(options))
            {
                await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
                db.TaxpayerProfiles.Add(profile);
                db.Filings.Add(filing);
                await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            }
            var probed = new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(probe).Options;
            var repository = new FilingRepository(new OptionsDbContextFactory(probed));

            var updated = await repository.TryUpdatePaymentNotesAsync(
                filing, FilingStatus.Filed, INVALID, TestContext.Current.CancellationToken);

            updated.Should().BeTrue();
            probe.ErrorCodes.Should().NotBeEmpty().And.OnlyContain(code => code == SQLITE_BUSY);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            SqliteDatabaseFiles.Delete(path);
        }
    }

    private const int SQLITE_BUSY = 5;

    private sealed class OptionsDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    /// <summary>Before each command of the repository, tries to take the write lock from a second connection.</summary>
    private sealed class WriteLockProbe(string connectionString) : DbCommandInterceptor
    {
        public List<int> ErrorCodes { get; } = [];

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            await using var other = new SqliteConnection(connectionString);
            await other.OpenAsync(cancellationToken);
            await using var begin = other.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE; ROLLBACK;";
            begin.CommandTimeout = 1;
            try
            {
                await begin.ExecuteNonQueryAsync(cancellationToken);
                ErrorCodes.Add(0);
            }
            catch (SqliteException ex)
            {
                ErrorCodes.Add(ex.SqliteErrorCode);
            }
            return result;
        }
    }
}
