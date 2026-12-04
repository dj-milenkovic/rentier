using Rentier.Tests.Common.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Services;
using Rentier.Infrastructure;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// Bootstraps real DI with the production AddInfrastructureServices registration and a SQLite temp file.
/// Applies migrations via IDatabaseInitializer (MigrateAsync) — not EnsureCreated.
/// Each test class creates its own instance for full data isolation.
/// </summary>
public sealed class ScenarioFixture : IAsyncLifetime
{
    private string? _dbPath;

    public IServiceProvider Services { get; private set; } = null!;

    /// <summary>The holiday importer the pipeline uses; scenarios may set up per-year results.</summary>
    public FakeHolidayImporter HolidayImporter { get; } = new();

    public async ValueTask InitializeAsync()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rentier_e2e_{Guid.NewGuid():N}.db");

        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));

        services.AddInfrastructureServices(_dbPath);

        // Override externals — last registration wins in .NET DI
        services.AddSingleton<ICredentialStore>(new FakeCredentialStore());
        services.AddSingleton(NSubstitute.Substitute.For<IMailboxSyncService>());
        // Holidays: no web calls. Each needed year imports with no holidays unless a scenario seeds some.
        services.AddSingleton<IHolidayImporter>(HolidayImporter);

        // The clock is registered by the Desktop composition root in production.
        // Pinned so no scenario depends on the machine clock; all scenario data predates it.
        services.AddSingleton<TimeProvider>(TestClock.Provider());

        // Application layer: command handlers
        services.AddSingleton<ReportProcessingGate>();
        services.AddTransient<ProcessReportsCommandHandler>();
        services.AddTransient<ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>>(sp =>
            new SerializedProcessReportsCommandHandler(
                sp.GetRequiredService<ProcessReportsCommandHandler>(),
                sp.GetRequiredService<ReportProcessingGate>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<SerializedProcessReportsCommandHandler>>()));
        services.AddTransient<
            ICommandHandler<ImportReportCommand, Result<Guid, Error>>,
            ImportReportCommandHandler>();
        services.AddTransient<
            ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>,
            ExportFilingCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>,
            UpdateFilingStatusCommandHandler>();
        services.AddTransient<
            ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>,
            SaveTaxpayerProfileCommandHandler>();
        services.AddTransient<
            ICommandHandler<AddImporterCommand, Result<Guid, Error>>,
            AddImporterCommandHandler>();

        Services = services.BuildServiceProvider();

        var dbInit = Services.GetRequiredService<IDatabaseInitializer>();
        await dbInit.InitializeAsync();
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public async ValueTask DisposeAsync()
    {
        if (Services is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();

        SqliteConnection.ClearAllPools();

        if (_dbPath is not null)
            SqliteDatabaseFiles.Delete(_dbPath);
    }
}
