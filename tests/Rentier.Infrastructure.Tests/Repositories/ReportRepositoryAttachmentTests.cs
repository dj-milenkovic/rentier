using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests.Repositories;

/// <summary>
/// The attachment BLOB must be read only where it is used (#191): never for the Reports grid or for
/// deletes, and one report at a time for processing. Asserted on the SQL the context executes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReportRepositoryAttachmentTests : IAsyncLifetime
{
    private const string ATTACHMENT_COLUMN = "AttachmentContent";

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _options = null!;
    private SqlCaptureInterceptor _sql = null!;
    private AppDbContext _context = null!;
    private ReportRepository _repository = null!;
    private Importer _importer = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await _connection.OpenAsync(ct);

        _sql = new SqlCaptureInterceptor();
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(_sql)
            .Options;

        _context = new AppDbContext(_options);
        await _context.Database.EnsureCreatedAsync(ct);
        _repository = new ReportRepository(new TestDbContextFactory(_options));

        _importer = Importer.Create("Test Importer");
        _context.Importers.Add(_importer);
        await _context.SaveChangesAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Report> SeedAsync(string name, DateOnly? emailDate = null, ReportStatus? status = null)
    {
        var report = Report.Create(_importer.Id, name, [1, 2, 3], 100L, TestClock.TODAY, emailDate);
        await _repository.AddAsync(report, TestContext.Current.CancellationToken);
        if (status is ReportStatus.Processed)
        {
            report.SetStatus(ReportStatus.Processed);
            await _repository.UpdateProcessingStateAsync(report, TestContext.Current.CancellationToken);
        }
        return report;
    }

    private async Task<int> CountReportsAsync()
    {
        await using var verify = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        return await verify.Reports.CountAsync(TestContext.Current.CancellationToken);
    }

    private async Task<byte[]?> StoredContentAsync(Guid id)
    {
        await using var verify = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        return await verify.Reports.Where(r => r.Id == id).Select(r => r.AttachmentContent)
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    // ── Grid projection ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetPagedAsync_AnyFilter_DoesNotReadAttachmentContent()
    {
        await SeedAsync("a.csv");
        await SeedAsync("b.csv");
        _sql.Clear();

        var filter = new ReportColumnFilter(
            NameContains: "csv",
            ImportDateContains: "20",
            StatusFilters: new HashSet<ReportStatus> { ReportStatus.Init },
            ImporterIds: [_importer.Id],
            FilingCountValue: 0);
        var (items, total) = await _repository.GetPagedAsync(
            filter, 0, 10, true, TestContext.Current.CancellationToken);

        items.Should().HaveCount(2);
        total.Should().Be(2);
        _sql.Commands.Should().NotBeEmpty().And.NotContain(c => c.Contains(ATTACHMENT_COLUMN));
    }

    [Fact]
    public async Task GetPagedAsync_NoFilter_DoesNotReadAttachmentContent()
    {
        await SeedAsync("a.csv");
        _sql.Clear();

        await _repository.GetPagedAsync(null, 0, 10, false, TestContext.Current.CancellationToken);

        _sql.Commands.Should().NotBeEmpty().And.NotContain(c => c.Contains(ATTACHMENT_COLUMN));
    }

    // ── Delete ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task DeleteManyAsync_ExistingReports_DeletesWithoutReadingAttachmentContent()
    {
        var r1 = await SeedAsync("a.csv");
        var r2 = await SeedAsync("b.csv");
        var keep = await SeedAsync("c.csv");
        _sql.Clear();

        await _repository.DeleteManyAsync([r1.Id, r2.Id], TestContext.Current.CancellationToken);

        (await StoredContentAsync(keep.Id)).Should().NotBeNull();
        (await CountReportsAsync()).Should().Be(1);
        _sql.Commands.Should().NotContain(c => c.Contains(ATTACHMENT_COLUMN));
    }

    [Fact]
    public async Task DeleteAsync_ExistingReport_DeletesWithoutReadingAttachmentContent()
    {
        var report = await SeedAsync("a.csv");
        _sql.Clear();

        await _repository.DeleteAsync(report.Id, TestContext.Current.CancellationToken);

        (await CountReportsAsync()).Should().Be(0);
        _sql.Commands.Should().NotContain(c => c.Contains(ATTACHMENT_COLUMN));
    }

    [Fact]
    public async Task DeleteManyAsync_UnknownIds_IsNoOp()
    {
        await SeedAsync("a.csv");

        await _repository.DeleteManyAsync([Guid.NewGuid(), Guid.NewGuid()], TestContext.Current.CancellationToken);

        (await CountReportsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DeleteManyAsync_MixOfKnownAndUnknownIds_DeletesKnown()
    {
        var known = await SeedAsync("a.csv");
        var other = await SeedAsync("b.csv");

        await _repository.DeleteManyAsync([known.Id, Guid.NewGuid()], TestContext.Current.CancellationToken);

        (await StoredContentAsync(known.Id)).Should().BeNull();
        (await StoredContentAsync(other.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task DeleteAsync_ReportWithFiling_KeepsFilingAndClearsItsReportLink()
    {
        var report = await SeedAsync("a.csv");
        var profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");
        _context.TaxpayerProfiles.Add(profile);
        var date = new DateOnly(2024, 6, 15);
        var filing = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "ACME", date, 1000m, 150m, 150m, 0m),
            profile.Id, date.AddDays(30), new FilingProvenance(ReportId: report.Id));
        _context.Filings.Add(filing);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _repository.DeleteAsync(report.Id, TestContext.Current.CancellationToken);

        await using var verify = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        var stored = await verify.Filings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        stored.ReportId.Should().BeNull();
    }

    // ── Unit of work ────────────────────────────────────────────────────────

    [Fact]
    public async Task DeleteManyAsync_StagedInUnitOfWork_DeletesNothingUntilSaved()
    {
        var report = await SeedAsync("a.csv");
        var factory = new EfUnitOfWorkFactory(new TestDbContextFactory(_options));

        await using var uow = factory.Create();
        await uow.Reports.DeleteManyAsync([report.Id], TestContext.Current.CancellationToken);

        (await CountReportsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DeleteManyAsync_StagedInUnitOfWork_DeletesOnSave()
    {
        var report = await SeedAsync("a.csv");
        var factory = new EfUnitOfWorkFactory(new TestDbContextFactory(_options));

        await using (var uow = factory.Create())
        {
            await uow.Reports.DeleteManyAsync([report.Id], TestContext.Current.CancellationToken);
            await uow.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await CountReportsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteAsync_ReportAddedInSameUnitOfWork_IsNeverInserted()
    {
        var factory = new EfUnitOfWorkFactory(new TestDbContextFactory(_options));
        var added = Report.Create(_importer.Id, "new.csv", [9], 1L, TestClock.TODAY);
        _sql.Clear();

        await using (var uow = factory.Create())
        {
            await uow.Reports.AddAsync(added, TestContext.Current.CancellationToken);
            await uow.Reports.DeleteAsync(added.Id, TestContext.Current.CancellationToken);
            await uow.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await CountReportsAsync()).Should().Be(0);
        _sql.Commands.Should().NotContain(c => c.Contains("INSERT INTO \"Reports\""));
    }

    // ── Pending reports ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetPendingIdsAsync_MixedStatuses_ReturnsOnlyInitIdsInStorageOrder()
    {
        var init1 = await SeedAsync("a.csv");
        await SeedAsync("done.csv", status: ReportStatus.Processed);
        var init2 = await SeedAsync("b.csv");
        var init3 = await SeedAsync("c.csv");

        var ids = await _repository.GetPendingIdsAsync(TestContext.Current.CancellationToken);
        // Processing order must equal the table's storage order, which an unordered full-entity read shows.
        var storageOrder = (await _context.Reports.AsNoTracking()
            .Where(r => r.Status == ReportStatus.Init)
            .ToListAsync(TestContext.Current.CancellationToken))
            .Select(r => r.Id);

        ids.Should().Equal(storageOrder);
        ids.Should().BeEquivalentTo([init1.Id, init2.Id, init3.Id]);
    }

    [Fact]
    public async Task GetPendingIdsAsync_Always_DoesNotReadAttachmentContent()
    {
        await SeedAsync("a.csv");
        _sql.Clear();

        await _repository.GetPendingIdsAsync(TestContext.Current.CancellationToken);

        _sql.Commands.Should().NotBeEmpty().And.NotContain(c => c.Contains(ATTACHMENT_COLUMN));
    }

    [Fact]
    public async Task GetPendingAsync_InitReport_ReturnsReportWithContent()
    {
        var report = await SeedAsync("a.csv");

        var loaded = await _repository.GetPendingAsync(report.Id, TestContext.Current.CancellationToken);

        loaded.Should().NotBeNull();
        loaded!.AttachmentContent.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task GetPendingAsync_ReportNotInit_ReturnsNull()
    {
        var report = await SeedAsync("done.csv", status: ReportStatus.Processed);

        var loaded = await _repository.GetPendingAsync(report.Id, TestContext.Current.CancellationToken);

        loaded.Should().BeNull();
    }

    [Fact]
    public async Task GetPendingAsync_UnknownId_ReturnsNull()
    {
        var loaded = await _repository.GetPendingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        loaded.Should().BeNull();
    }

    [Fact]
    public async Task GetPendingAsync_InitReport_ReturnsUntrackedEntity()
    {
        var report = await SeedAsync("a.csv");

        var loaded = await _repository.GetPendingAsync(report.Id, TestContext.Current.CancellationToken);

        _context.Entry(loaded!).State.Should().Be(EntityState.Detached);
    }

    // ── Download ────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetAttachmentAsync_ExistingReport_ReturnsImporterDatesAndContent()
    {
        var emailDate = new DateOnly(2026, 11, 19);
        var report = await SeedAsync("statement.csv", emailDate);

        var attachment = await _repository.GetAttachmentAsync(report.Id, TestContext.Current.CancellationToken);

        attachment.Should().NotBeNull();
        attachment!.ImporterId.Should().Be(_importer.Id);
        attachment.ImportDate.Should().Be(TestClock.TODAY);
        attachment.EmailDate.Should().Be(emailDate);
        attachment.Content.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task GetAttachmentAsync_UnknownId_ReturnsNull()
    {
        var attachment = await _repository.GetAttachmentAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        attachment.Should().BeNull();
    }
}
