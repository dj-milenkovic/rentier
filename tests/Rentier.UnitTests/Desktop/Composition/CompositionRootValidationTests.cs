using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Logging;
using Rentier.Desktop.ViewModels;
using Rentier.Infrastructure;
using Xunit;

namespace Rentier.UnitTests.Desktop.Composition;

/// <summary>
/// Issue #222: the app's root container is never disposed, so a scoped service resolved from it, or a
/// type asking for <c>AppDbContext</c>, would quietly live for the whole session. The production
/// container is built with <see cref="CompositionRoot.ServiceProviderOptions"/>, which turns both into
/// a startup failure; these tests pin that the real registrations pass that validation. Building the
/// provider validates call sites only: no service is constructed and the database is never opened.
/// </summary>
public class CompositionRootValidationTests
{
    private static IServiceCollection ProductionServices()
    {
        // The same registration calls, in the same order, as App.OnFrameworkInitializationCompleted.
        var services = new ServiceCollection();
        var scratch = Path.Combine(Path.GetTempPath(), $"rentier_validation_{Guid.NewGuid():N}");
        services.AddRentierLogging(LoggingSession.CreateDisabled(scratch));
        var dbPath = Path.Combine(scratch, "rentier.db");
        services.AddInfrastructureServices(dbPath);
        services.AddDesktopServices();
        return services;
    }

    [Fact]
    public void BuildServiceProvider_ProductionRegistrationsWithValidation_Succeeds()
    {
        var services = ProductionServices();

        var build = () => services.BuildServiceProvider(CompositionRoot.ServiceProviderOptions).Dispose();

        build.Should().NotThrow(
            because: "every registration must be constructible without resolving a scoped service from the root");
    }

    [Fact]
    public void BuildServiceProvider_ServiceAskingForDbContext_FailsAtStartup()
    {
        var services = ProductionServices();
        // Transient: ValidateScopes alone would let it build and fail only when first resolved.
        services.AddTransient<ServiceAskingForDbContext>();

        var build = () => services.BuildServiceProvider(CompositionRoot.ServiceProviderOptions).Dispose();

        build.Should().Throw<AggregateException>(
            because: "AppDbContext is not injectable; only IDbContextFactory<AppDbContext> is");
    }

    [Fact]
    public void GetRequiredService_ShellNavigation_OpensAFreshManualFilingFormEachTime()
    {
        // ShellNavigation is registered by factory, which ValidateOnBuild cannot look into (#193).
        // Constructing the pages opens no database: they load only when shown.
        using var provider = ProductionServices().BuildServiceProvider(CompositionRoot.ServiceProviderOptions);
        var shell = provider.GetRequiredService<ShellNavigation>();

        shell.CreateManualFiling().Should().NotBeSameAs(shell.CreateManualFiling());
    }

    [Fact]
    public void ServiceProviderOptions_Always_ValidatesScopesAndOnBuild()
    {
        var options = CompositionRoot.ServiceProviderOptions;

        (options.ValidateScopes && options.ValidateOnBuild).Should().BeTrue();
    }

    private sealed class ServiceAskingForDbContext(Rentier.Infrastructure.Persistence.AppDbContext db)
    {
        public Rentier.Infrastructure.Persistence.AppDbContext Db { get; } = db;
    }
}
