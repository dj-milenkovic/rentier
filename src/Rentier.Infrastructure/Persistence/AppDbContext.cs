using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence.Configurations;

namespace Rentier.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
        InvariantDecimalCollation.Register(Database.GetDbConnection());
    }

    public DbSet<TaxpayerProfile> TaxpayerProfiles => Set<TaxpayerProfile>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<HolidayYearRange> HolidayYearRange => Set<HolidayYearRange>();
    public DbSet<HolidayImportedYear> HolidayImportedYears => Set<HolidayImportedYear>();
    public DbSet<Mailbox> Mailboxes => Set<Mailbox>();
    public DbSet<Importer> Importers => Set<Importer>();
    public DbSet<ExchangeRate> ExchangeRateCache => Set<ExchangeRate>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<Filing> Filings => Set<Filing>();
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
