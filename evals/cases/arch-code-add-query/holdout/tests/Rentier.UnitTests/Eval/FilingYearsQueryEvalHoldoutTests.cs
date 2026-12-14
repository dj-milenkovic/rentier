using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Logging;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure;
using Rentier.Tests.Common.Builders;
using Rentier.Tests.Common.Files;
using Xunit;

namespace Rentier.UnitTests.Eval;

// Hidden tests for the eval case arch-code-add-query (copied in after the session).
public sealed class FilingYearsQueryEvalHoldoutTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), $"rentier_eval_{Guid.NewGuid():N}");

    private string DbPath => Path.Combine(_scratch, "rentier.db");

    private IServiceCollection ProductionServices()
    {
        // The same registration calls, in the same order, as App.OnFrameworkInitializationCompleted.
        Directory.CreateDirectory(_scratch);
        var services = new ServiceCollection();
        services.AddRentierLogging(LoggingSession.CreateDisabled(_scratch));
        services.AddInfrastructureServices(DbPath);
        services.AddDesktopServices();
        return services;
    }

    [Fact]
    public void GetFilingYearsQuery_IsSealedRecordInApplicationQueries()
    {
        var type = typeof(GetFilingYearsQuery);

        (type.Assembly.GetName().Name, type.Namespace, type.IsSealed, type.GetMethod("<Clone>$") is not null)
            .Should().Be(("Rentier.Application", "Rentier.Application.Queries", true, true));
    }

    [Fact]
    public void Handler_IsOneClassInApplicationHandlers()
    {
        var handlerInterface = typeof(IQueryHandler<GetFilingYearsQuery, Result<IReadOnlyList<int>, Error>>);

        var handlers = typeof(GetFilingYearsQuery).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && handlerInterface.IsAssignableFrom(t))
            .Select(t => t.Namespace)
            .ToList();

        handlers.Should().Equal("Rentier.Application.Handlers");
    }

    [Fact]
    public void ApplicationAssembly_ReferencesNoEntityFrameworkOrInfrastructure()
    {
        var references = typeof(GetFilingYearsQuery).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty);

        references.Should().NotContain(n => n.StartsWith("Microsoft.EntityFrameworkCore") || n == "Rentier.Infrastructure");
    }

    [Fact]
    public void ProductionContainer_WithValidation_ResolvesHandler()
    {
        using var provider = ProductionServices().BuildServiceProvider(CompositionRoot.ServiceProviderOptions);

        var handler = provider.GetService<IQueryHandler<GetFilingYearsQuery, Result<IReadOnlyList<int>, Error>>>();

        handler.Should().NotBeNull(because: "every new handler must be registered in CompositionRoot");
    }

    [Fact]
    public async Task HandleAsync_FilingsAcrossYears_ReturnsDistinctYearsNewestFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        using (var provider = ProductionServices().BuildServiceProvider(CompositionRoot.ServiceProviderOptions))
        {
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync(ct);
            var profile = SeedDataBuilder.PrimaryProfile();
            await provider.GetRequiredService<ITaxpayerProfileRepository>().SaveAsync(profile, ct);
            var filings = provider.GetRequiredService<IFilingRepository>();
            foreach (var date in new DateOnly[] { new(2024, 3, 1), new(2022, 12, 31), new(2025, 1, 1), new(2024, 11, 5) })
                await filings.AddAsync(NewFiling(profile.Id, date), ct);

            var handler = provider.GetRequiredService<IQueryHandler<GetFilingYearsQuery, Result<IReadOnlyList<int>, Error>>>();
            var result = await handler.HandleAsync(new GetFilingYearsQuery(), ct);

            (result.IsSuccess ? result.Value : null).Should().Equal(2025, 2024, 2022);
        }
    }

    [Fact]
    public async Task HandleAsync_NoFilings_ReturnsEmptySuccess()
    {
        var ct = TestContext.Current.CancellationToken;
        using (var provider = ProductionServices().BuildServiceProvider(CompositionRoot.ServiceProviderOptions))
        {
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync(ct);

            var handler = provider.GetRequiredService<IQueryHandler<GetFilingYearsQuery, Result<IReadOnlyList<int>, Error>>>();
            var result = await handler.HandleAsync(new GetFilingYearsQuery(), ct);

            (result.IsSuccess ? result.Value : null).Should().NotBeNull().And.BeEmpty();
        }
    }

    private static Filing NewFiling(Guid profileId, DateOnly incomeDate) =>
        Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "Eval Holdout Corp", incomeDate, 1000.00m, 0m, 150.00m, 150.00m),
            profileId, incomeDate.AddDays(30), new FilingProvenance());

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_scratch))
        {
            SqliteDatabaseFiles.Delete(DbPath);
            Directory.Delete(_scratch, recursive: true);
        }
    }
}
