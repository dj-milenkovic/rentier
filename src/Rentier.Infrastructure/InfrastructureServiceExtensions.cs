using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Infrastructure.ExchangeRates;
using Rentier.Infrastructure.Parsing;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Scraping;
using Rentier.Infrastructure.Security;
using Rentier.Infrastructure.Serialization;
using Rentier.Infrastructure.Sync;
using Rentier.Infrastructure.ReleaseNotes;
using Rentier.Infrastructure.Updates;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// Registers all infrastructure services (DbContext, repositories, HTTP clients, credential
    /// store, parsers, serializers, sync, updates, database initializer). This is the single
    /// entry point the composition root (Rentier.Desktop bootstrap) calls. It does no I/O: the
    /// platform credential store is chosen on first use (<see cref="LazyCredentialStore"/>).
    /// </summary>
    /// <param name="services">The DI service collection to register into.</param>
    /// <param name="dbPath">Absolute path to the SQLite database file.</param>
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services, string dbPath)
    {
        services.AddDbContextFactory<AppDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
        services.RemoveAll<AppDbContext>();
        services.AddTransient<ITaxpayerProfileRepository, TaxpayerProfileRepository>();
        services.AddTransient<IHolidayRepository, HolidayRepository>();
        services.AddHttpClient<IHolidayImporter, TimeAndDateHolidayScraper>();
        services.AddTransient<IHolidayCalendarProvider, HolidayCalendarProvider>();
        services.AddTransient<IMailboxRepository, MailboxRepository>();
        services.AddTransient<IImporterRepository, ImporterRepository>();

        services.AddSingleton<ICredentialStore, LazyCredentialStore>();

        services.AddTransient<IExchangeRateCacheRepository, ExchangeRateCacheRepository>();
        services.AddHttpClient<NbsExchangeRateFetcher>();
        services.AddHttpClient<NbsWebScraper>();
        services.AddTransient<IExchangeRateFetcher>(sp =>
            new CompositeExchangeRateFetcher(
                sp.GetRequiredService<NbsExchangeRateFetcher>(),
                sp.GetRequiredService<NbsWebScraper>()));
        services.AddTransient<IExchangeRateResolver, ExchangeRateResolver>();
        services.AddTransient<IStatementParser, IbkrCsvParser>();
        services.AddTransient<IReportRepository, ReportRepository>();
        services.AddTransient<IFilingRepository, FilingRepository>();
        services.AddTransient<IUnitOfWorkFactory, EfUnitOfWorkFactory>();
        services.AddTransient<IUserPreferenceRepository, UserPreferenceRepository>();
        services.AddTransient<IXmlFilingSerializer, PpOpoXmlSerializer>();
        services.AddTransient<IMailboxSyncService, ImapMailboxSyncService>();
        services.AddSingleton<IUpdateService, VelopackUpdateService>();
        services.AddSingleton<IInstalledReleaseNotesSource, EmbeddedReleaseNotesSource>();
        services.AddTransient<IDatabaseInitializer, DatabaseInitializer>();
        return services;
    }
}
