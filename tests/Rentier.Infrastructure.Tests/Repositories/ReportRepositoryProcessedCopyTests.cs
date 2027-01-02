using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Infrastructure.Tests.Repositories;

[Trait("Category", "Integration")]
public sealed class ReportRepositoryProcessedCopyTests : IAsyncLifetime
{
    private static readonly byte[] Content = [1, 2, 3];

    private SqliteConnection _connection = null!;
    private SqlCaptureInterceptor _sql = null!;
    private AppDbContext _context = null!;
    private ReportRepository _repository = null!;
    private Importer _importer = null!;
    private TaxpayerProfile _profile = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await _connection.OpenAsync(ct);

        _sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(_sql)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(ct);
        _repository = new ReportRepository(new TestDbContextFactory(options));

        _importer = Importer.Create("Test Importer");
        _profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");
        _context.Importers.Add(_importer);
        _context.TaxpayerProfiles.Add(_profile);
        await _context.SaveChangesAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Report> SeedAsync(
        byte[]? content, ReportStatus status = ReportStatus.Processed, bool withFiling = true)
    {
        var report = Report.Create(_importer.Id, "statement.csv", content, null, TestClock.TODAY);
        if (status != ReportStatus.Init)
            report.SetStatus(status);
        _context.Reports.Add(report);

        if (withFiling)
        {
            var date = new DateOnly(2024, 1, 15);
            _context.Filings.Add(Filing.CreateFromIncome(
                new FilingInfo(IncomeType.Dividend, "AAPL", date, 2821.04m, 423.16m, 423.16m, 0.00m),
                _profile.Id, new DateOnly(2024, 2, 14), new FilingProvenance(ReportId: report.Id)));
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return report;
    }

    private Task<bool> HasProcessedCopyAsync(byte[] content, Guid? importerId = null) =>
        _repository.HasProcessedCopyAsync(importerId ?? _importer.Id, content, TestContext.Current.CancellationToken);

    [Fact]
    public async Task HasProcessedCopyAsync_ProcessedReportWithSameContent_ReturnsTrue()
    {
        await SeedAsync(Content);

        var found = await HasProcessedCopyAsync([1, 2, 3]);

        found.Should().BeTrue();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_SameContent_ComparesInSqlWithoutSelectingAttachment()
    {
        await SeedAsync(Content);
        _sql.Clear();

        await HasProcessedCopyAsync(Content);

        var sql = _sql.Commands.Should().ContainSingle().Subject;
        TestContext.Current.TestOutputHelper!.WriteLine(sql);
        sql.Should().StartWith("SELECT EXISTS").And.Contain("\"AttachmentContent\" = @");
    }

    [Fact]
    public async Task HasProcessedCopyAsync_ProcessedReportWithoutFiling_ReturnsTrue()
    {
        await SeedAsync(Content, withFiling: false);

        var found = await HasProcessedCopyAsync(Content);

        found.Should().BeTrue();
    }

    [Theory]
    [InlineData(ReportStatus.Init)]
    [InlineData(ReportStatus.Error)]
    [InlineData(ReportStatus.PartialError)]
    public async Task HasProcessedCopyAsync_ReportNotProcessed_ReturnsFalse(ReportStatus status)
    {
        await SeedAsync(Content, status);

        var found = await HasProcessedCopyAsync(Content);

        found.Should().BeFalse();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_SameLengthDifferentBytes_ReturnsFalse()
    {
        await SeedAsync(Content);

        var found = await HasProcessedCopyAsync([1, 2, 4]);

        found.Should().BeFalse();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_SameContentOtherImporter_ReturnsFalse()
    {
        await SeedAsync(Content);

        var found = await HasProcessedCopyAsync(Content, Guid.NewGuid());

        found.Should().BeFalse();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_StoredContentNull_ReturnsFalse()
    {
        await SeedAsync(null);

        var found = await HasProcessedCopyAsync(Content);

        found.Should().BeFalse();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_EmptyContent_ReturnsFalse()
    {
        await SeedAsync([]);

        var found = await HasProcessedCopyAsync([]);

        found.Should().BeFalse();
    }

    [Fact]
    public async Task HasProcessedCopyAsync_ReportDeleted_ReturnsFalse()
    {
        var report = await SeedAsync(Content);
        await _repository.DeleteAsync(report.Id, TestContext.Current.CancellationToken);

        var found = await HasProcessedCopyAsync(Content);

        found.Should().BeFalse();
    }
}
