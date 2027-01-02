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
using Rentier.Application.Queries;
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

    /// <summary>Set below Warning before initialization to inspect everything the app logs.</summary>
    public LogLevel MinimumLogLevel { get; init; } = LogLevel.Warning;

    public async ValueTask InitializeAsync()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rentier_e2e_{Guid.NewGuid():N}.db");

        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(MinimumLogLevel));

        services.AddInfrastructureServices(_dbPath);

        services.AddSingleton<ICredentialStore>(new FakeCredentialStore());
        services.AddSingleton(NSubstitute.Substitute.For<IMailboxSyncService>());
        services.AddSingleton<IHolidayImporter>(HolidayImporter);

        services.AddSingleton<TimeProvider>(TestClock.Provider());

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
            ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>,
            UpdateFilingPaymentNotesCommandHandler>();
        services.AddTransient<
            ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>,
            SaveTaxpayerProfileCommandHandler>();
        services.AddTransient<
            ICommandHandler<AddImporterCommand, Result<Guid, Error>>,
            AddImporterCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>,
            UpdateImporterCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>,
            DeleteReportCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>,
            DeleteFilingCommandHandler>();
        services.AddTransient<
            ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>,
            CreateManualFilingCommandHandler>();
        services.AddTransient<
            IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>,
            GetReportAttachmentQueryHandler>();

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
