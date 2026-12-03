using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public sealed class ImporterRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private ImporterRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync();
        _repository = new ImporterRepository(new TestDbContextFactory(_connection));
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static Importer MakeImporter(string name = "Test")
        => Importer.Create(name, ReportType.IbkrCsv);

    [Fact]
    public async Task GetAllAsync_Empty_ReturnsEmptyList()
    {
        var result = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_NewImporter_PersistsCorrectly()
    {
        var importer = MakeImporter("My Importer");
        await _repository.AddAsync(importer, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().HaveCount(1);

        var saved = all[0];
        saved.Id.Should().Be(importer.Id);
        saved.DisplayName.Should().Be("My Importer");
        saved.ReportType.Should().Be(ReportType.IbkrCsv);
        saved.TaxpayerProfileId.Should().BeNull();
        saved.MailboxId.Should().BeNull();
        saved.FromFilter.Should().Be(string.Empty);
        saved.SubjectFilter.Should().Be(string.Empty);
        saved.AttachmentRegex.Should().Be(string.Empty);
        saved.PaymentNotes.Should().Be(string.Empty);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsImporter()
    {
        var importer = MakeImporter();
        await _repository.AddAsync(importer, TestContext.Current.CancellationToken);

        var found = await _repository.GetByIdAsync(importer.Id, TestContext.Current.CancellationToken);
        found.Should().NotBeNull();
        found!.Id.Should().Be(importer.Id);
    }

    [Fact]
    public async Task GetByIdAsync_NotFound_ReturnsNull()
    {
        var found = await _repository.GetByIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        found.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_ExistingImporter_UpdatesAllFields()
    {
        var importer = MakeImporter("Original");
        await _repository.AddAsync(importer, TestContext.Current.CancellationToken);

        importer.UpdateDetails(new ImporterDetails("Updated", ReportType.IbkrCsv, null, null, "from@x.com", "Subject:", @"\d+", "Notes"));
        await _repository.UpdateAsync(importer, TestContext.Current.CancellationToken);

        var found = await _repository.GetByIdAsync(importer.Id, TestContext.Current.CancellationToken);
        found!.DisplayName.Should().Be("Updated");
        found.FromFilter.Should().Be("from@x.com");
        found.SubjectFilter.Should().Be("Subject:");
        found.AttachmentRegex.Should().Be(@"\d+");
        found.PaymentNotes.Should().Be("Notes");
    }

    [Fact]
    public async Task DeleteAsync_ExistingImporter_RemovesEntity()
    {
        var importer = MakeImporter();
        await _repository.AddAsync(importer, TestContext.Current.CancellationToken);

        await _repository.DeleteAsync(importer.Id, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAsync_NonExistentId_DoesNotThrow()
    {
        var act = async () => await _repository.DeleteAsync(Guid.NewGuid());
        await act.Should().NotThrowAsync();
    }

    // ── Long-lived repository (issues #119, #222) ───────────────────────────
    // Pages keep their handlers, and so their repositories, for as long as they are open. A
    // repository must never act on a copy cached by one of its earlier calls; each call opens
    // its own context, and these tests pin that a row changed elsewhere is seen as it is now.

    private AppDbContext CreateOtherContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task GetByIdAsync_UpdatedThroughAnotherContext_ReturnsCurrentValues()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = MakeImporter();
        await _repository.AddAsync(importer, ct);
        await using var otherContext = CreateOtherContext();
        var other = new ImporterRepository(new TestDbContextFactory(_connection));
        var edited = (await other.GetByIdAsync(importer.Id, ct))!;
        edited.UpdateDetails(new ImporterDetails(
            "Renamed", ReportType.IbkrCsv, null, null, string.Empty, string.Empty, string.Empty, "New notes"));
        await other.UpdateAsync(edited, ct);

        var result = await _repository.GetByIdAsync(importer.Id, ct);

        result!.PaymentNotes.Should().Be("New notes");
    }

    [Fact]
    public async Task GetByIdAsync_RowDeletedThroughAnotherContext_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = MakeImporter();
        await _repository.AddAsync(importer, ct);
        await using var otherContext = CreateOtherContext();
        await new ImporterRepository(new TestDbContextFactory(_connection)).DeleteAsync(importer.Id, ct);

        var result = await _repository.GetByIdAsync(importer.Id, ct);

        result.Should().BeNull();
    }

    private static Importer MakeFilteredImporter(string fromFilter)
    {
        var importer = MakeImporter();
        importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, null, fromFilter, "Activity Statement", @".*\.csv", ""));
        return importer;
    }

    [Fact]
    public async Task UpdateSyncedUidAsync_FiltersUnchanged_SavesCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = MakeFilteredImporter("ibkr@example.com");
        await _repository.AddAsync(importer, ct);
        importer.RecordSyncedUid(120);

        await _repository.UpdateSyncedUidAsync(importer, ct);

        (await _repository.GetByIdAsync(importer.Id, ct))!.LastSyncedUid.Should().Be(120);
    }

    [Fact]
    public async Task UpdateSyncedUidAsync_FiltersUnchanged_ReturnsTrue()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = MakeFilteredImporter("ibkr@example.com");
        await _repository.AddAsync(importer, ct);
        importer.RecordSyncedUid(120);

        var saved = await _repository.UpdateSyncedUidAsync(importer, ct);

        saved.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateSyncedUidAsync_FilterEditedDuringSync_KeepsTheClearedCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var syncing = MakeFilteredImporter("ibkr@example.com");
        syncing.RecordSyncedUid(50);
        await _repository.AddAsync(syncing, ct);
        var edited = (await _repository.GetByIdAsync(syncing.Id, ct))!;
        edited.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, null, "other@example.com", "Activity Statement", @".*\.csv", ""));
        await _repository.UpdateAsync(edited, ct);
        syncing.RecordSyncedUid(120);

        var saved = await _repository.UpdateSyncedUidAsync(syncing, ct);

        saved.Should().BeFalse();
        (await _repository.GetByIdAsync(syncing.Id, ct))!.LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public async Task UpdateSyncedUidAsync_ImporterDeleted_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = MakeFilteredImporter("ibkr@example.com");
        await _repository.AddAsync(importer, ct);
        await _repository.DeleteAsync(importer.Id, ct);
        importer.RecordSyncedUid(120);

        var saved = await _repository.UpdateSyncedUidAsync(importer, ct);

        saved.Should().BeFalse();
    }
}
