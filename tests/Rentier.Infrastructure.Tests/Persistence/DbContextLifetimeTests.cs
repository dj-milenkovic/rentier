using System.Collections;
using System.Reflection;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests.Persistence;

/// <summary>
/// Issue #222: the desktop app resolves repositories from the root container, which is never
/// disposed. Microsoft.Extensions.DependencyInjection keeps every disposable it creates from the
/// root until the container is disposed, so a repository that took <see cref="AppDbContext"/>
/// from DI leaked one context per resolution (eight per visit to the Manual Filing page).
/// Repositories now open a short-lived context per call through
/// <c>IDbContextFactory&lt;AppDbContext&gt;</c>; the root must hold none.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DbContextLifetimeTests : IAsyncLifetime
{
    private const int VISITS = 5;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"rentier_lifetime_{Guid.NewGuid():N}.db");
    private ServiceProvider _provider = null!;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await services.AddInfrastructureServicesAsync(_dbPath, NullLogger.Instance);
        services.AddSingleton<ICredentialStore>(new FakeCredentialStore());
        services.AddSingleton(TimeProvider.System);
        // The validation the desktop composition root switches on (CompositionRoot.ServiceProviderOptions):
        // a scoped service resolved from the root, or a registration that cannot be built, throws.
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        await _provider.GetRequiredService<IDatabaseInitializer>()
            .InitializeAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
            File.Delete(path);
    }

    [Fact]
    public async Task RootProvider_RepositoriesResolvedAndUsedRepeatedly_RetainsNoDbContext()
    {
        var ct = TestContext.Current.CancellationToken;

        // The repository graph behind one Manual Filing visit (ManualFilingHandlers), resolved
        // from the root exactly as the desktop app does, and used once so contexts are created.
        for (var visit = 0; visit < VISITS; visit++)
        {
            await _provider.GetRequiredService<IHolidayRepository>().GetHolidayConfAsync(ct);
            await _provider.GetRequiredService<IFilingRepository>().GetAllAsync(ct);
            await _provider.GetRequiredService<ITaxpayerProfileRepository>().GetAsync(ct);
            await _provider.GetRequiredService<IExchangeRateCacheRepository>()
                .GetAsync(new DateOnly(2025, 1, 2), "USD", ct);
            _provider.GetRequiredService<IExchangeRateResolver>();
            await using (_provider.GetRequiredService<IUnitOfWorkFactory>().Create()) { }
        }

        RootDisposables(_provider).OfType<AppDbContext>().Should().BeEmpty(
            because: "every context must be owned and disposed by the operation that opened it, " +
                     "not captured by the never-disposed root container");
    }

    [Fact]
    public void AddInfrastructureServicesAsync_ContextType_IsNotResolvable()
    {
        // AddDbContextFactory also registers the context itself (scoped); resolved from the root it
        // would be kept for the whole session, the #222 leak. Only the factory may be injected.
        _provider.GetService<AppDbContext>().Should().BeNull(
            because: "consumers must take IDbContextFactory<AppDbContext> and own each context they open");
    }

    /// <summary>
    /// The objects the root scope will dispose when the container is disposed. Read through
    /// MS.DI internals (stable since .NET 6); fails loudly rather than passing if they move.
    /// </summary>
    private static IEnumerable<object> RootDisposables(ServiceProvider provider)
    {
        const BindingFlags INSTANCE = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var root = typeof(ServiceProvider).GetProperty("Root", INSTANCE)?.GetValue(provider)
            ?? throw new InvalidOperationException("ServiceProvider.Root not found; update this test for the new MS.DI internals.");
        var disposables = root.GetType().GetField("_disposables", INSTANCE)
            ?? throw new InvalidOperationException("ServiceProviderEngineScope._disposables not found; update this test for the new MS.DI internals.");
        return (disposables.GetValue(root) as IEnumerable)?.Cast<object>() ?? [];
    }
}
