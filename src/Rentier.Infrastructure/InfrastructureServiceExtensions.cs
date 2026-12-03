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
        // A context factory, never an injected context: this desktop app resolves most services from
        // the root container, which is never disposed and keeps every disposable it creates (#222).
        // Each repository call opens and disposes its own context, so a write commits on its own and a
        // read never sees a copy cached by an earlier call (#119). Operations that must commit several
        // writes atomically go through IUnitOfWorkFactory, whose unit of work owns one shared context.
        // Not pooled (AddPooledDbContextFactory): a desktop app opens a handful of contexts per user
        // action, so pooling's saving is negligible next to SQLite I/O, and plain contexts need no reset.
        // Each context opens its own connection, so concurrent writes contend for SQLite's file lock.
        // DatabaseInitializer switches the file to WAL, so readers are not blocked by a write; a write
        // that meets another write is retried by Microsoft.Data.Sqlite until the command timeout
        // (30 s default, the "Default Timeout" keyword), which is ample for this app's millisecond writes.
        services.AddDbContextFactory<AppDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
        // AddDbContextFactory also registers the context itself as a scoped service. Remove it, so asking
        // for AppDbContext fails at container build (ValidateOnBuild) instead of quietly handing out a
        // context the root would keep for the whole session (#222). The factory does not resolve it.
        services.RemoveAll<AppDbContext>();
        services.AddTransient<ITaxpayerProfileRepository, TaxpayerProfileRepository>();
        services.AddTransient<IHolidayRepository, HolidayRepository>();
        services.AddHttpClient<IHolidayImporter, TimeAndDateHolidayScraper>();
        services.AddTransient<IHolidayCalendarProvider, HolidayCalendarProvider>();
        services.AddTransient<IMailboxRepository, MailboxRepository>();
        services.AddTransient<IImporterRepository, ImporterRepository>();

        // Credential store: the platform store is chosen on first use, not here, so a slow or
        // missing keyring daemon never holds up startup (#192).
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
