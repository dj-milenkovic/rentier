using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Application.Filings;
using Rentier.Application.Enums;
using Rentier.Application.Queries;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public class FilingRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private FilingRepository _repository = null!;
    private SqlCaptureInterceptor _repositorySql = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        _repositorySql = new SqlCaptureInterceptor();
        _repository = new FilingRepository(new TestDbContextFactory(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .AddInterceptors(_repositorySql)
                .Options));
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static TaxpayerProfile MakeProfile()
        => new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");

    private static Filing MakeFiling(
        Guid profileId, string entity = "ACME", DateOnly? date = null, decimal gross = 1000m,
        string? currency = "USD", IncomeType incomeType = IncomeType.Dividend, Guid? reportId = null)
    {
        var d = date ?? new DateOnly(2024, 6, 15);
        return Filing.CreateFromIncome(
            new FilingInfo(incomeType, entity, d, gross, 150m, 150m, 0m),
            profileId, d.AddDays(30), new FilingProvenance(ReportId: reportId, IncomeCurrency: currency));
    }

    private static IncomeEventKey Key(
        Guid profileId, string entity, DateOnly date, string currency = "USD", IncomeType incomeType = IncomeType.Dividend)
        => new(profileId, incomeType, entity, date, currency);

    private async Task<TaxpayerProfile> SeedProfileAsync()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return profile;
    }

    [Fact]
    public async Task AddAsync_ValidFiling_PersistedInDb()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = MakeFiling(profile.Id);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().HaveCount(1);
        all[0].Id.Should().Be(filing.Id);
        all[0].PayingEntity.Should().Be("ACME");
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsFiling()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = MakeFiling(profile.Id);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var result = await _repository.GetByIdAsync(filing.Id, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result!.Id.Should().Be(filing.Id);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        var result = await _repository.GetByIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        result.Should().BeNull();
    }

    // Pages keep their handlers, and so their repositories, for as long as they are open. A
    // repository must never act on a copy cached by one of its earlier calls; each call opens
    // its own context, and these tests pin that a row changed elsewhere is seen as it is now.

    private async Task<(Filing Filing, FilingRepository Other, AppDbContext OtherContext)> SeedFiledWithSecondRepositoryAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, ct);
        await _context.SaveChangesAsync(ct);
        var filing = MakeFiling(profile.Id);
        filing.AdvanceStatus(FilingStatus.Filed);
        await _repository.AddAsync(filing, ct);

        var otherContext = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        return (filing, new FilingRepository(new TestDbContextFactory(_connection)), otherContext);
    }

    [Fact]
    public async Task GetByIdAsync_RowChangedThroughAnotherContext_ReturnsCurrentValues()
    {
        var ct = TestContext.Current.CancellationToken;
        var (filing, other, otherContext) = await SeedFiledWithSecondRepositoryAsync();
        await using var _ = otherContext;
        await _repository.GetByIdAsync(filing.Id, ct);
        var paid = (await other.GetByIdAsync(filing.Id, ct))!;
        paid.AdvanceStatus(FilingStatus.Paid);
        await other.UpdateAsync(paid, ct);

        var result = await _repository.GetByIdAsync(filing.Id, ct);

        result!.Status.Should().Be(FilingStatus.Paid);
    }

    [Fact]
    public async Task UpdateAsync_AfterAnotherContextChangedTheStatus_DoesNotRevertIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var (filing, other, otherContext) = await SeedFiledWithSecondRepositoryAsync();
        await using var _ = otherContext;
        await _repository.GetByIdAsync(filing.Id, ct);
        var paid = (await other.GetByIdAsync(filing.Id, ct))!;
        paid.AdvanceStatus(FilingStatus.Paid);
        await other.UpdateAsync(paid, ct);

        var current = (await _repository.GetByIdAsync(filing.Id, ct))!;
        current.SetPaymentReference("97 1234");
        await _repository.UpdateAsync(current, ct);

        await using var freshContext = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        var stored = await freshContext.Filings.AsNoTracking().SingleAsync(f => f.Id == filing.Id, ct);
        stored.Status.Should().Be(FilingStatus.Paid);
    }

    [Fact]
    public async Task GetByIdAsync_RowDeletedThroughAnotherContext_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var (filing, other, otherContext) = await SeedFiledWithSecondRepositoryAsync();
        await using var _ = otherContext;
        await _repository.GetByIdAsync(filing.Id, ct);
        await other.DeleteAsync(filing.Id, ct);

        var result = await _repository.GetByIdAsync(filing.Id, ct);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_EntityDiffersOnlyInCase_ReturnsFiling()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var date = new DateOnly(2024, 6, 15);
        await _repository.AddAsync(MakeFiling(profile.Id, "Interactive Brokers", date, 1000m), TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "INTERACTIVE BROKERS", date), TestContext.Current.CancellationToken);

        result.Should().ContainSingle();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_UnknownTaxpayer_ReturnsEmpty()
    {
        var result = await _repository.GetByIncomeEventAsync(Key(Guid.NewGuid(), "ACME", new DateOnly(2024, 1, 1)), TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_SameEventDifferentGross_ReturnsFiling()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var date = new DateOnly(2024, 6, 15);
        var filing = MakeFiling(profile.Id, "ACME", date, 1000m);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "ACME", date), TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].GrossIncomeRsd.Should().Be(1000m);
    }

    [Fact]
    public async Task GetByIncomeEventAsync_DifferentDate_ReturnsEmpty()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = MakeFiling(profile.Id, "ACME", new DateOnly(2024, 6, 15), 1000m);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "ACME", new DateOnly(2024, 6, 16)), TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_DifferentEntity_ReturnsEmpty()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var date = new DateOnly(2024, 6, 15);
        var filing = MakeFiling(profile.Id, "ACME", date, 1000m);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "OTHER", date), TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_SameEventDifferentCurrency_ReturnsEmpty()
    {
        var profile = await SeedProfileAsync();
        var date = new DateOnly(2024, 6, 30);
        await _repository.AddAsync(MakeFiling(profile.Id, "Interactive Brokers", date, currency: "USD",
            incomeType: IncomeType.Interest), TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(
            Key(profile.Id, "Interactive Brokers", date, "EUR", IncomeType.Interest), TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_SameEventDifferentIncomeType_ReturnsEmpty()
    {
        var profile = await SeedProfileAsync();
        var date = new DateOnly(2024, 6, 15);
        await _repository.AddAsync(MakeFiling(profile.Id, "ACME", date, incomeType: IncomeType.Dividend),
            TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(
            Key(profile.Id, "ACME", date, incomeType: IncomeType.Interest), TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIncomeEventAsync_CurrencyDiffersOnlyInCase_ReturnsFiling()
    {
        var profile = await SeedProfileAsync();
        var date = new DateOnly(2024, 6, 15);
        await _repository.AddAsync(MakeFiling(profile.Id, "ACME", date, currency: "USD"), TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "ACME", date, "usd"), TestContext.Current.CancellationToken);

        result.Should().ContainSingle();
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    public async Task GetByIncomeEventAsync_LegacyFilingWithoutCurrency_MatchesAnyCurrency(string currency)
    {
        var profile = await SeedProfileAsync();
        var date = new DateOnly(2024, 6, 15);
        await _repository.AddAsync(MakeFiling(profile.Id, "ACME", date, currency: null), TestContext.Current.CancellationToken);

        var result = await _repository.GetByIncomeEventAsync(Key(profile.Id, "ACME", date, currency), TestContext.Current.CancellationToken);

        result.Should().ContainSingle();
    }

    [Fact]
    public async Task AddAsync_FilingWithIncomeCurrency_CurrencyPersisted()
    {
        var profile = await SeedProfileAsync();
        var filing = MakeFiling(profile.Id, currency: "eur");
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);
        _context.ChangeTracker.Clear();

        var loaded = await _repository.GetByIdAsync(filing.Id, TestContext.Current.CancellationToken);

        loaded!.IncomeCurrency.Should().Be("EUR");
    }

    [Fact]
    public async Task GetByReportIdAsync_WithMatchingReport_ReturnsFiling()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var importer = Importer.Create("Test");
        await _context.Importers.AddAsync(importer, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var report = Report.Create(importer.Id, "report.csv", null, null, TestClock.TODAY);
        await _context.Reports.AddAsync(report, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "ACME", new DateOnly(2024, 6, 15), 1000m, 0m, 150m, 150m),
            profile.Id, new DateOnly(2024, 7, 15), new FilingProvenance(ReportId: report.Id));
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var results = await _repository.GetByReportIdAsync(report.Id, TestContext.Current.CancellationToken);
        results.Should().HaveCount(1);
        results[0].ReportId.Should().Be(report.Id);
    }

    [Fact]
    public async Task GetByReportIdAsync_NoMatch_ReturnsEmpty()
    {
        var results = await _repository.GetByReportIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        results.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateAsync_ModifiedFiling_PersistsChanges()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = MakeFiling(profile.Id);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        filing.AdvanceStatus(FilingStatus.Filed);
        await _repository.UpdateAsync(filing, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(filing.Id, TestContext.Current.CancellationToken);
        retrieved!.Status.Should().Be(FilingStatus.Filed);
    }

    [Fact]
    public async Task DeleteAsync_ExistingFiling_RemovesFromDb()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var filing = MakeFiling(profile.Id);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        await _repository.DeleteAsync(filing.Id, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAsync_UnknownId_IsNoOp()
    {
        var act = async () => await _repository.DeleteAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task GetPagedAsync_AllFilter_ReturnsAllFilings()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var init = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        var filed = MakeFiling(profile.Id, date: new DateOnly(2024, 2, 1));
        var paid = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));

        filed.AdvanceStatus(FilingStatus.Filed);
        paid.AdvanceStatus(FilingStatus.Filed);
        paid.AdvanceStatus(FilingStatus.Paid);

        await _repository.AddAsync(init, TestContext.Current.CancellationToken);
        await _repository.AddAsync(filed, TestContext.Current.CancellationToken);
        await _repository.AddAsync(paid, TestContext.Current.CancellationToken);

        var (items, total) = await _repository.GetPagedAsync(0, 100, ct: TestContext.Current.CancellationToken);

        items.Should().HaveCount(3);
        total.Should().Be(3);
    }

    [Fact]
    public async Task GetPagedAsync_DefaultSort_ReturnsFilingDeadlineDescending()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var later = MakeFiling(profile.Id, date: new DateOnly(2024, 6, 1));
        var earlier = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        var middle = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));

        await _repository.AddAsync(later, TestContext.Current.CancellationToken);
        await _repository.AddAsync(earlier, TestContext.Current.CancellationToken);
        await _repository.AddAsync(middle, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, ct: TestContext.Current.CancellationToken);

        items[0].FilingDeadline.Should().BeAfter(items[1].FilingDeadline);
        items[1].FilingDeadline.Should().BeAfter(items[2].FilingDeadline);
    }

    [Fact]
    public async Task GetPagedAsync_Pagination_SkipsAndTakesCorrectly()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        for (var i = 1; i <= 5; i++)
            await _repository.AddAsync(MakeFiling(profile.Id, date: new DateOnly(2024, i, 1)), TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(2, 2, ct: TestContext.Current.CancellationToken);

        items.Should().HaveCount(2);
        items[0].FilingDeadline.Should().Be(new DateOnly(2024, 3, 1).AddDays(30));
    }

    [Fact]
    public async Task GetPagedAsync_ReturnsTotalCountBeforePaging()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        for (var i = 1; i <= 5; i++)
            await _repository.AddAsync(MakeFiling(profile.Id, date: new DateOnly(2024, i, 1)), TestContext.Current.CancellationToken);

        var (items, total) = await _repository.GetPagedAsync(0, 2, ct: TestContext.Current.CancellationToken);

        items.Should().HaveCount(2);
        total.Should().Be(5);
    }

    [Fact]
    public async Task GetPagedAsync_SortByFilingDeadlineDescending_MostRecentFirst()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        var f2 = MakeFiling(profile.Id, date: new DateOnly(2024, 6, 1));
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.FilingDeadline, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].FilingDeadline.Should().BeAfter(items[1].FilingDeadline);
    }

    [Fact]
    public async Task GetPagedAsync_SortByFilingDeadlineAscending_EarliestFirst()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = MakeFiling(profile.Id, date: new DateOnly(2024, 6, 1));
        var f2 = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.FilingDeadline, sortDescending: false, ct: TestContext.Current.CancellationToken);

        items[0].FilingDeadline.Should().BeBefore(items[1].FilingDeadline);
    }

    [Fact]
    public async Task GetPagedAsync_SortByPayingEntityDescending_OrdersAlphabeticallyDescending()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var fA = MakeFiling(profile.Id, entity: "Alpha Corp");
        var fZ = MakeFiling(profile.Id, entity: "Zeta Corp");
        await _repository.AddAsync(fA, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fZ, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.PayingEntity, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].PayingEntity.Should().Be("Zeta Corp");
        items[1].PayingEntity.Should().Be("Alpha Corp");
    }

    [Fact]
    public async Task GetPagedAsync_SortByStatusDescending_PaidFirst()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var fInit = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        var fFiled = MakeFiling(profile.Id, date: new DateOnly(2024, 2, 1));
        var fPaid = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));
        fFiled.AdvanceStatus(FilingStatus.Filed);
        fPaid.AdvanceStatus(FilingStatus.Filed);
        fPaid.AdvanceStatus(FilingStatus.Paid);
        await _repository.AddAsync(fInit, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fFiled, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fPaid, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.Status, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].Status.Should().Be(FilingStatus.Paid);
        items[2].Status.Should().Be(FilingStatus.Init);
    }

    [Fact]
    public async Task GetPagedAsync_TieBreaker_DuplicatePrimarySort_SecondaryIdAscIsApplied()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));
        var f2 = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.FilingDeadline, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items.Should().HaveCount(2);
        var ids = items.Select(i => i.Id).ToList();
        var sorted = ids.OrderBy(id => id).ToList();
        ids.Should().Equal(sorted);
    }

    private async Task<(Importer importer, Report report, TaxpayerProfile profile)> SeedReportAsync()
    {
        var importer = Importer.Create("Test Importer");
        await _context.Importers.AddAsync(importer);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var report = Report.Create(importer.Id, "stmt.csv", null, null, TestClock.TODAY);
        await _context.Reports.AddAsync(report);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        return (importer, report, profile);
    }

    [Fact]
    public async Task DeleteByReportIdAsync_WhenFilingsExist_DeletesAllMatchingFilings()
    {
        var (_, report, profile) = await SeedReportAsync();
        for (var i = 0; i < 3; i++)
        {
            var f = Filing.CreateFromIncome(
                new FilingInfo(IncomeType.Dividend, $"Co{i}", new DateOnly(2024, 1 + i, 15), 1000m, 0m, 150m, 150m),
                profile.Id, new DateOnly(2024, 2 + i, 15), new FilingProvenance(ReportId: report.Id));
            await _repository.AddAsync(f, TestContext.Current.CancellationToken);
        }

        await _repository.DeleteByReportIdAsync(report.Id, TestContext.Current.CancellationToken);

        var remaining = await _repository.GetByReportIdAsync(report.Id, TestContext.Current.CancellationToken);
        remaining.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteByReportIdAsync_WhenNoFilingsExist_IsIdempotentAndDoesNotThrow()
    {
        var (_, report, _) = await SeedReportAsync();

        var act = async () => await _repository.DeleteByReportIdAsync(report.Id, TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task DeleteByReportIdAsync_WhenCalledTwice_IsIdempotent()
    {
        var (_, report, profile) = await SeedReportAsync();
        var f = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "ACME", new DateOnly(2024, 3, 15), 1000m, 0m, 150m, 150m),
            profile.Id, new DateOnly(2024, 4, 15), new FilingProvenance(ReportId: report.Id));
        await _repository.AddAsync(f, TestContext.Current.CancellationToken);

        await _repository.DeleteByReportIdAsync(report.Id, TestContext.Current.CancellationToken);
        var act = async () => await _repository.DeleteByReportIdAsync(report.Id, TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task DeleteByReportIdAsync_OnlyDeletesFilingsMatchingReportId()
    {
        var (_, report1, profile) = await SeedReportAsync();

        var importer2 = Importer.Create("Other");
        await _context.Importers.AddAsync(importer2, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var report2 = Report.Create(importer2.Id, "other.csv", null, null, TestClock.TODAY);
        await _context.Reports.AddAsync(report2, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "Co1", new DateOnly(2024, 1, 15), 1000m, 0m, 150m, 150m),
            profile.Id, new DateOnly(2024, 2, 15), new FilingProvenance(ReportId: report1.Id));
        var f2 = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "Co2", new DateOnly(2024, 3, 15), 2000m, 0m, 300m, 300m),
            profile.Id, new DateOnly(2024, 4, 15), new FilingProvenance(ReportId: report2.Id));
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);

        await _repository.DeleteByReportIdAsync(report1.Id, TestContext.Current.CancellationToken);

        var remaining = await _repository.GetByReportIdAsync(report2.Id, TestContext.Current.CancellationToken);
        remaining.Should().HaveCount(1);
        remaining[0].Id.Should().Be(f2.Id);
    }

    private async Task<(Report Report1, Report Report2, Report Report3)> SeedThreeReportsWithOneFilingEachAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, report1, profile) = await SeedReportAsync();
        var importer = Importer.Create("Other");
        await _context.Importers.AddAsync(importer, ct);
        var report2 = Report.Create(importer.Id, "second.csv", null, null, TestClock.TODAY);
        var report3 = Report.Create(importer.Id, "third.csv", null, null, TestClock.TODAY);
        await _context.Reports.AddRangeAsync([report2, report3], ct);
        await _context.SaveChangesAsync(ct);

        var month = 1;
        foreach (var report in new[] { report1, report2, report3 })
        {
            await _repository.AddAsync(Filing.CreateFromIncome(
                new FilingInfo(IncomeType.Dividend, $"Co{month}", new DateOnly(2024, month, 15), 1000m, 0m, 150m, 150m),
                profile.Id, new DateOnly(2024, month + 1, 15), new FilingProvenance(ReportId: report.Id)), ct);
            month++;
        }

        return (report1, report2, report3);
    }

    [Fact]
    public async Task DeleteByReportIdsAsync_SeveralReports_DeletesTheirFilings()
    {
        var ct = TestContext.Current.CancellationToken;
        var (report1, report2, _) = await SeedThreeReportsWithOneFilingEachAsync();

        await _repository.DeleteByReportIdsAsync([report1.Id, report2.Id], ct);

        var remaining = await _repository.GetAllAsync(ct);
        remaining.Select(f => f.ReportId).Should().NotContain([report1.Id, report2.Id]);
    }

    [Fact]
    public async Task DeleteByReportIdsAsync_SeveralReports_KeepsFilingsOfOtherReports()
    {
        var ct = TestContext.Current.CancellationToken;
        var (report1, report2, report3) = await SeedThreeReportsWithOneFilingEachAsync();

        await _repository.DeleteByReportIdsAsync([report1.Id, report2.Id], ct);

        var remaining = await _repository.GetAllAsync(ct);
        remaining.Should().ContainSingle().Which.ReportId.Should().Be(report3.Id);
    }

    [Fact]
    public async Task DeleteByReportIdsAsync_EmptyList_DeletesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedThreeReportsWithOneFilingEachAsync();

        await _repository.DeleteByReportIdsAsync([], ct);

        (await _repository.GetAllAsync(ct)).Should().HaveCount(3);
    }

    private async Task<(Guid ProfileId, Guid ReportAId, Guid ReportBId)> SeedTwoReportsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (importer, reportA, profile) = await SeedReportAsync();
        var reportB = Report.Create(importer.Id, "second.csv", null, null, TestClock.TODAY);
        await _context.Reports.AddAsync(reportB, ct);
        await _context.SaveChangesAsync(ct);
        return (profile.Id, reportA.Id, reportB.Id);
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_TwoReports_ReturnsCountAndEarliestIncomeDatePerReport()
    {
        var ct = TestContext.Current.CancellationToken;
        var (profileId, reportAId, reportBId) = await SeedTwoReportsAsync();
        await _repository.AddAsync(MakeFiling(profileId, "Later", new DateOnly(2027, 1, 2), reportId: reportAId), ct);
        await _repository.AddAsync(MakeFiling(profileId, "Earlier", new DateOnly(2026, 12, 31), reportId: reportAId), ct);
        await _repository.AddAsync(MakeFiling(profileId, "Single", new DateOnly(2026, 11, 20), reportId: reportBId), ct);

        var result = await _repository.GetAggregatesByReportIdsAsync([reportAId, reportBId], ct);

        result.Should().Equal(new Dictionary<Guid, (int Count, DateOnly? EarliestDate)>
        {
            [reportAId] = (2, new DateOnly(2026, 12, 31)),
            [reportBId] = (1, new DateOnly(2026, 11, 20)),
        });
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_PaidFilingOnTheSameDate_IsCounted()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, report, profile) = await SeedReportAsync();
        var date = new DateOnly(2026, 12, 31);
        var paid = MakeFiling(profile.Id, "Paid", date, reportId: report.Id);
        paid.AdvanceStatus(FilingStatus.Filed);
        paid.AdvanceStatus(FilingStatus.Paid);
        await _repository.AddAsync(MakeFiling(profile.Id, "Unpaid", date, reportId: report.Id), ct);
        await _repository.AddAsync(paid, ct);

        var result = await _repository.GetAggregatesByReportIdsAsync([report.Id], ct);

        result.Should().Equal(new Dictionary<Guid, (int Count, DateOnly? EarliestDate)>
        {
            [report.Id] = (2, date),
        });
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_SeveralReports_RunsOneGroupedQuery()
    {
        var ct = TestContext.Current.CancellationToken;
        var (report1, report2, report3) = await SeedThreeReportsWithOneFilingEachAsync();
        _repositorySql.Clear();

        await _repository.GetAggregatesByReportIdsAsync([report1.Id, report2.Id, report3.Id], ct);

        _repositorySql.Commands.Should().ContainSingle().Which.Should().Contain("GROUP BY");
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_ReportWithoutFilings_IsAbsentFromResult()
    {
        var ct = TestContext.Current.CancellationToken;
        var (profileId, reportAId, emptyReportId) = await SeedTwoReportsAsync();
        await _repository.AddAsync(MakeFiling(profileId, reportId: reportAId), ct);

        var result = await _repository.GetAggregatesByReportIdsAsync([reportAId, emptyReportId], ct);

        result.Keys.Should().BeEquivalentTo([reportAId]);
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_ManualFilingWithoutReport_IsNotCounted()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, report, profile) = await SeedReportAsync();
        await _repository.AddAsync(MakeFiling(profile.Id, "FromReport", new DateOnly(2027, 1, 2), reportId: report.Id), ct);
        await _repository.AddAsync(MakeFiling(profile.Id, "Manual", new DateOnly(2026, 12, 31)), ct);

        var result = await _repository.GetAggregatesByReportIdsAsync([report.Id], ct);

        result.Should().Equal(new Dictionary<Guid, (int Count, DateOnly? EarliestDate)>
        {
            [report.Id] = (1, new DateOnly(2027, 1, 2)),
        });
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_ReportNotRequested_IsAbsentFromResult()
    {
        var ct = TestContext.Current.CancellationToken;
        var (report1, _, report3) = await SeedThreeReportsWithOneFilingEachAsync();

        var result = await _repository.GetAggregatesByReportIdsAsync([report1.Id, report3.Id], ct);

        result.Keys.Should().BeEquivalentTo([report1.Id, report3.Id]);
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_EmptyIds_ReturnsEmpty()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedThreeReportsWithOneFilingEachAsync();

        var result = await _repository.GetAggregatesByReportIdsAsync([], ct);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAggregatesByReportIdsAsync_EmptyIds_RunsNoQuery()
    {
        await _repository.GetAggregatesByReportIdsAsync([], TestContext.Current.CancellationToken);

        _repositorySql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteManyAsync_WithMultipleIds_RemovesAll()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        var f2 = MakeFiling(profile.Id, date: new DateOnly(2024, 2, 1));
        var f3 = MakeFiling(profile.Id, date: new DateOnly(2024, 3, 1));
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f3, TestContext.Current.CancellationToken);

        await _repository.DeleteManyAsync([f1.Id, f2.Id], TestContext.Current.CancellationToken);

        var remaining = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        remaining.Should().HaveCount(1);
        remaining[0].Id.Should().Be(f3.Id);
    }

    [Fact]
    public async Task DeleteManyAsync_WithEmptyList_NoException()
    {
        var act = async () => await _repository.DeleteManyAsync([], TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task GetPagedAsync_SortByIncomeType_ReturnsCorrectOrder()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var fDividend = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "DivCo", new DateOnly(2024, 1, 1), 1000m, 0m, 150m, 150m),
            profile.Id, new DateOnly(2024, 2, 1), new FilingProvenance());
        var fInterest = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Interest, "IntCo", new DateOnly(2024, 2, 1), 1000m, 0m, 150m, 150m),
            profile.Id, new DateOnly(2024, 3, 1), new FilingProvenance());
        await _repository.AddAsync(fDividend, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fInterest, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.IncomeType, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].IncomeType.Should().Be(IncomeType.Interest);
        items[1].IncomeType.Should().Be(IncomeType.Dividend);
    }

    [Fact]
    public async Task GetPagedAsync_SortByTaxPayable_ReturnsCorrectOrder()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var fLow = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "Co1", new DateOnly(2024, 1, 1), 1000m, 0m, 100m, 100m),
            profile.Id, new DateOnly(2024, 2, 1), new FilingProvenance());
        var fHigh = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "Co2", new DateOnly(2024, 2, 1), 2000m, 0m, 400m, 400m),
            profile.Id, new DateOnly(2024, 3, 1), new FilingProvenance());
        await _repository.AddAsync(fLow, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fHigh, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.TaxPayable, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].TaxPayableRsd.Should().Be(400m);
        items[1].TaxPayableRsd.Should().Be(100m);
    }

    [Theory]
    [InlineData("sr-Latn-RS", false)]
    [InlineData("sr-Latn-RS", true)]
    [InlineData("fr-FR", false)]
    [InlineData("fr-FR", true)]
    [InlineData("ar-SA", false)]
    [InlineData("ar-SA", true)]
    [InlineData("fa-IR", false)]
    [InlineData("fa-IR", true)]
    public async Task GetPagedAsync_SortByTaxPayableUnderRegionCulture_ReturnsNumericOrder(string culture, bool descending)
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        decimal[] payables = [9.5m, 100.5m, 10.25m, 1000m, 2.75m];
        for (var i = 0; i < payables.Length; i++)
        {
            var filing = Filing.CreateFromIncome(
                new FilingInfo(IncomeType.Dividend, $"Co{i}", new DateOnly(2024, 1, 1 + i), 10000m, 0m, payables[i], payables[i]),
                profile.Id, new DateOnly(2024, 2, 1 + i), new FilingProvenance());
            await _repository.AddAsync(filing, TestContext.Current.CancellationToken);
        }
        using var _ = new CultureScope(culture);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.TaxPayable, sortDescending: descending, ct: TestContext.Current.CancellationToken);

        items.Select(i => i.TaxPayableRsd).Should().Equal(
            descending ? new[] { 1000m, 100.5m, 10.25m, 9.5m, 2.75m } : new[] { 2.75m, 9.5m, 10.25m, 100.5m, 1000m });
    }

    [Fact]
    public async Task GetPagedAsync_SortByPaymentReference_ReturnsCorrectOrder()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var fAlpha = MakeFiling(profile.Id, date: new DateOnly(2024, 1, 1));
        fAlpha.AdvanceStatus(FilingStatus.Filed);
        fAlpha.SetPaymentReference("AAA-001");
        var fZeta = MakeFiling(profile.Id, date: new DateOnly(2024, 2, 1));
        fZeta.AdvanceStatus(FilingStatus.Filed);
        fZeta.SetPaymentReference("ZZZ-999");
        await _repository.AddAsync(fAlpha, TestContext.Current.CancellationToken);
        await _repository.AddAsync(fZeta, TestContext.Current.CancellationToken);

        var (items, _) = await _repository.GetPagedAsync(0, 100, FilingSortColumn.PaymentReference, sortDescending: true, ct: TestContext.Current.CancellationToken);

        items[0].PaymentReference.Should().Be("ZZZ-999");
        items[1].PaymentReference.Should().Be("AAA-001");
    }

    [Fact]
    public async Task GetPagedAsync_FilterByStatus_ReturnsOnlyMatchingFilings()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var init1 = MakeFiling(profile.Id, "CompanyA");
        var init2 = MakeFiling(profile.Id, "CompanyB");
        var filed = MakeFiling(profile.Id, "CompanyC");
        filed.AdvanceStatus(FilingStatus.Filed);
        await _repository.AddAsync(init1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(init2, TestContext.Current.CancellationToken);
        await _repository.AddAsync(filed, TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(Status: FilingStatus.Init);
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(2);
        items.Should().AllSatisfy(f => f.Status.Should().Be(FilingStatus.Init));
    }

    [Fact]
    public async Task GetPagedAsync_FilterByIncomeType_ReturnsOnlyMatchingFilings()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var div = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "DivCo", new DateOnly(2024, 3, 1), 1000m, 150m, 150m, 0m),
            profile.Id, new DateOnly(2024, 6, 15), new FilingProvenance());
        var interest = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Interest, "IntCo", new DateOnly(2024, 3, 2), 500m, 75m, 75m, 0m),
            profile.Id, new DateOnly(2024, 6, 16), new FilingProvenance());
        await _repository.AddAsync(div, TestContext.Current.CancellationToken);
        await _repository.AddAsync(interest, TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(IncomeType: IncomeType.Dividend);
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(1);
        items[0].PayingEntity.Should().Be("DivCo");
    }

    [Fact]
    public async Task GetPagedAsync_FilterByPayingEntityContains_CaseInsensitive()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _repository.AddAsync(MakeFiling(profile.Id, "ACME Corporation"), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, "Globex Corp"), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, "Initech Ltd"), TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(PayingEntity: "corp");
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(2);
        items.Should().Contain(f => f.PayingEntity == "ACME Corporation");
        items.Should().Contain(f => f.PayingEntity == "Globex Corp");
    }

    [Fact]
    public async Task GetPagedAsync_FilterByFilingDeadlineExact()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var target = new DateOnly(2024, 7, 15);
        await _repository.AddAsync(MakeFiling(profile.Id, "A", target), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, "B", new DateOnly(2024, 8, 15)), TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(FilingDeadline: target.AddDays(30));
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(1);
        items[0].FilingDeadline.Should().Be(target.AddDays(30));
    }

    [Fact]
    public async Task GetPagedAsync_CombinedFilter_StatusAndIncomeType()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var f1 = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "DivInit", new DateOnly(2024, 3, 1), 1000m, 150m, 150m, 0m),
            profile.Id, new DateOnly(2024, 6, 15), new FilingProvenance());
        var f2 = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Interest, "IntInit", new DateOnly(2024, 3, 2), 500m, 75m, 75m, 0m),
            profile.Id, new DateOnly(2024, 6, 16), new FilingProvenance());
        var f3 = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "DivFiled", new DateOnly(2024, 3, 3), 800m, 120m, 120m, 0m),
            profile.Id, new DateOnly(2024, 6, 17), new FilingProvenance());
        f3.AdvanceStatus(FilingStatus.Filed);
        await _repository.AddAsync(f1, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f2, TestContext.Current.CancellationToken);
        await _repository.AddAsync(f3, TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(Status: FilingStatus.Init, IncomeType: IncomeType.Dividend);
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(1);
        items[0].PayingEntity.Should().Be("DivInit");
    }

    [Fact]
    public async Task GetPagedAsync_FilterWithNoMatch_ReturnsEmpty()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _repository.AddAsync(MakeFiling(profile.Id, "ACME"), TestContext.Current.CancellationToken);

        var cf = new FilingColumnFilter(PayingEntity: "XYZ_NOT_FOUND");
        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: cf, ct: TestContext.Current.CancellationToken);

        total.Should().Be(0);
        items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_NullColumnFilter_ReturnsSameResultsAsNoFilter()
    {
        var profile = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(profile, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _repository.AddAsync(MakeFiling(profile.Id, "A"), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, "B"), TestContext.Current.CancellationToken);

        var (items, total) = await _repository.GetPagedAsync(0, 30, columnFilter: null, ct: TestContext.Current.CancellationToken);

        total.Should().Be(2);
        items.Should().HaveCount(2);
    }
}
