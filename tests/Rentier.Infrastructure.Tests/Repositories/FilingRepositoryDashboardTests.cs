using System.Globalization;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;

namespace Rentier.Infrastructure.Tests.Repositories;

[Trait("Category", "Integration")]
public class FilingRepositoryDashboardTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private FilingRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        _repository = new FilingRepository(new TestDbContextFactory(_connection));
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static TaxpayerProfile MakeProfile()
        => new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "Test User", "Belgrade", "018");

    private static Filing MakeFiling(
        Guid profileId,
        DateOnly deadline,
        FilingStatus status = FilingStatus.Init,
        string entity = "ACME",
        decimal taxPayable = 100m)
    {
        // grossTaxPayable == taxPayable with whtPaid == 0 satisfies the domain invariant:
        // TaxPayableRsd == Math.Max(GrossTaxPayable - WhtPaid, 0)
        var f = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, entity, new DateOnly(2024, 3, 1), 1000m, 0m, taxPayable, taxPayable),
            profileId, deadline, new FilingProvenance());
        if (status == FilingStatus.Filed) f.AdvanceStatus(FilingStatus.Filed);
        if (status == FilingStatus.Paid) { f.AdvanceStatus(FilingStatus.Filed); f.AdvanceStatus(FilingStatus.Paid); }
        return f;
    }

    private async Task<TaxpayerProfile> AddProfileAsync()
    {
        var p = MakeProfile();
        await _context.TaxpayerProfiles.AddAsync(p);
        await _context.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task GetUpcomingAsync_ReturnsOnlyInitAndFiled_WithinDays()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var initFiling = MakeFiling(profile.Id, today.AddDays(5), FilingStatus.Init);
        var filedFiling = MakeFiling(profile.Id, today.AddDays(10), FilingStatus.Filed);
        await _repository.AddAsync(initFiling, TestContext.Current.CancellationToken);
        await _repository.AddAsync(filedFiling, TestContext.Current.CancellationToken);

        var result = await _repository.GetUpcomingAsync(today, 30, TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
        result.Should().Contain(f => f.Status == FilingStatus.Init);
        result.Should().Contain(f => f.Status == FilingStatus.Filed);
    }

    [Fact]
    public async Task GetUpcomingAsync_ExcludesPaid()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var paidFiling = MakeFiling(profile.Id, today.AddDays(5), FilingStatus.Paid);
        await _repository.AddAsync(paidFiling, TestContext.Current.CancellationToken);

        var result = await _repository.GetUpcomingAsync(today, 30, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUpcomingAsync_ExcludesOutsideDateRange()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var tooEarly = MakeFiling(profile.Id, today.AddDays(-1), FilingStatus.Init);
        var tooLate = MakeFiling(profile.Id, today.AddDays(31), FilingStatus.Init);
        var inRange = MakeFiling(profile.Id, today.AddDays(15), FilingStatus.Init);
        await _repository.AddAsync(tooEarly, TestContext.Current.CancellationToken);
        await _repository.AddAsync(tooLate, TestContext.Current.CancellationToken);
        await _repository.AddAsync(inRange, TestContext.Current.CancellationToken);

        var result = await _repository.GetUpcomingAsync(today, 30, TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be(inRange.Id);
    }

    [Fact]
    public async Task GetUpcomingAsync_OrdersByDeadlineAscending()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var later = MakeFiling(profile.Id, today.AddDays(20), FilingStatus.Init);
        var sooner = MakeFiling(profile.Id, today.AddDays(5), FilingStatus.Init);
        await _repository.AddAsync(later, TestContext.Current.CancellationToken);
        await _repository.AddAsync(sooner, TestContext.Current.CancellationToken);

        var result = await _repository.GetUpcomingAsync(today, 30, TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
        result[0].FilingDeadline.Should().BeBefore(result[1].FilingDeadline);
    }

    [Fact]
    public async Task GetOverdueAsync_ReturnsBeforeToday_ExcludesPaid()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var overdueInit = MakeFiling(profile.Id, today.AddDays(-5), FilingStatus.Init);
        var overdueFiled = MakeFiling(profile.Id, today.AddDays(-10), FilingStatus.Filed);
        var overduePaid = MakeFiling(profile.Id, today.AddDays(-3), FilingStatus.Paid);
        await _repository.AddAsync(overdueInit, TestContext.Current.CancellationToken);
        await _repository.AddAsync(overdueFiled, TestContext.Current.CancellationToken);
        await _repository.AddAsync(overduePaid, TestContext.Current.CancellationToken);

        var result = await _repository.GetOverdueAsync(today, TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
        result.Should().NotContain(f => f.Status == FilingStatus.Paid);
    }

    [Fact]
    public async Task GetOverdueAsync_ExcludesToday()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var todayFiling = MakeFiling(profile.Id, today, FilingStatus.Init);
        await _repository.AddAsync(todayFiling, TestContext.Current.CancellationToken);

        var result = await _repository.GetOverdueAsync(today, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetOverdueAsync_OrdersByDeadlineAscending()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var newer = MakeFiling(profile.Id, today.AddDays(-1), FilingStatus.Init);
        var older = MakeFiling(profile.Id, today.AddDays(-10), FilingStatus.Init);
        await _repository.AddAsync(newer, TestContext.Current.CancellationToken);
        await _repository.AddAsync(older, TestContext.Current.CancellationToken);

        var result = await _repository.GetOverdueAsync(today, TestContext.Current.CancellationToken);

        result.Should().HaveCount(2);
        result[0].FilingDeadline.Should().BeBefore(result[1].FilingDeadline);
    }

    [Fact]
    public async Task GetFilingStatsAsync_CountsCorrectly()
    {
        var profile = await AddProfileAsync();
        var deadline = new DateOnly(2024, 6, 30);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline, FilingStatus.Init), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(1), FilingStatus.Init), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(2), FilingStatus.Filed), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(3), FilingStatus.Paid), TestContext.Current.CancellationToken);

        var (initCount, filedCount, paidCount, _) = await _repository.GetFilingStatsAsync(TestContext.Current.CancellationToken);

        initCount.Should().Be(2);
        filedCount.Should().Be(1);
        paidCount.Should().Be(1);
    }

    [Fact]
    public async Task GetFilingStatsAsync_TotalUnpaidExcludesPaid()
    {
        var profile = await AddProfileAsync();
        var deadline = new DateOnly(2024, 6, 30);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline, FilingStatus.Init, taxPayable: 100m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(1), FilingStatus.Filed, taxPayable: 200m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(2), FilingStatus.Paid, taxPayable: 500m), TestContext.Current.CancellationToken);

        var (_, _, _, totalUnpaid) = await _repository.GetFilingStatsAsync(TestContext.Current.CancellationToken);

        totalUnpaid.Should().Be(300m);
    }

    [Fact]
    public async Task GetUpcomingAsync_DeadlineIsToday_IsIncludedAndNotOverdue()
    {
        var profile = await AddProfileAsync();
        var today = new DateOnly(2024, 6, 1);
        var dueToday = MakeFiling(profile.Id, today, FilingStatus.Init);
        await _repository.AddAsync(dueToday, TestContext.Current.CancellationToken);

        var upcoming = await _repository.GetUpcomingAsync(today, 30, TestContext.Current.CancellationToken);
        var overdue = await _repository.GetOverdueAsync(today, TestContext.Current.CancellationToken);

        upcoming.Should().ContainSingle().Which.Id.Should().Be(dueToday.Id);
        overdue.Should().BeEmpty();
    }

    [Theory]
    [InlineData("2024-06-01", 30, "2024-07-01", true)]
    [InlineData("2024-06-01", 30, "2024-07-02", false)]
    [InlineData("2026-12-20", 30, "2027-01-19", true)]
    [InlineData("2026-12-20", 30, "2027-01-20", false)]
    [InlineData("2024-02-01", 29, "2024-03-01", true)]
    [InlineData("2024-02-01", 29, "2024-03-02", false)]
    public async Task GetUpcomingAsync_WindowEnd_IsInclusive(string todayIso, int days, string deadlineIso, bool expected)
    {
        var profile = await AddProfileAsync();
        var today = DateOnly.ParseExact(todayIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var deadline = DateOnly.ParseExact(deadlineIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var filing = MakeFiling(profile.Id, deadline, FilingStatus.Init);
        await _repository.AddAsync(filing, TestContext.Current.CancellationToken);

        var result = await _repository.GetUpcomingAsync(today, days, TestContext.Current.CancellationToken);

        (result.Count == 1).Should().Be(expected);
    }

    [Fact]
    public async Task GetFilingStatsAsync_FractionalAmounts_SumsExactlyExcludingPaid()
    {
        var profile = await AddProfileAsync();
        var deadline = new DateOnly(2024, 6, 30);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline, FilingStatus.Init, taxPayable: 0.10m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(1), FilingStatus.Init, taxPayable: 0.20m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(2), FilingStatus.Filed, taxPayable: 1234.56m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(3), FilingStatus.Filed, taxPayable: 999999999.99m), TestContext.Current.CancellationToken);
        await _repository.AddAsync(MakeFiling(profile.Id, deadline.AddDays(4), FilingStatus.Paid, taxPayable: 5.55m), TestContext.Current.CancellationToken);

        var (_, _, _, totalUnpaid) = await _repository.GetFilingStatsAsync(TestContext.Current.CancellationToken);

        totalUnpaid.Should().Be(1000001234.85m);
    }

    [Fact]
    public async Task GetFilingStatsAsync_EmptyDatabase_ReturnsZeros()
    {
        var (initCount, filedCount, paidCount, totalUnpaid) = await _repository.GetFilingStatsAsync(TestContext.Current.CancellationToken);

        initCount.Should().Be(0);
        filedCount.Should().Be(0);
        paidCount.Should().Be(0);
        totalUnpaid.Should().Be(0m);
    }
}
