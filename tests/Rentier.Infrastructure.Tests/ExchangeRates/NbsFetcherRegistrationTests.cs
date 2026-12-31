using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.ExchangeRates;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

[Trait("Category", "Integration")]
public sealed class NbsFetcherRegistrationTests : IDisposable
{
    private readonly ServiceProvider _provider;

    public NbsFetcherRegistrationTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddInfrastructureServices(Path.Combine(Path.GetTempPath(), $"rentier_nbs_{Guid.NewGuid():N}.db"));
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = false, ValidateScopes = true });
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public void GetService_ExchangeRateFetcher_ResolvesNbsWebScraper()
    {
        var fetcher = _provider.GetRequiredService<IExchangeRateFetcher>();

        fetcher.Should().BeOfType<NbsWebScraper>();
    }

    [Fact]
    public void GetService_ExchangeRateResolver_ResolvesWithScraperAndTimeProvider()
    {
        var act = () => _provider.GetRequiredService<IExchangeRateResolver>();

        act.Should().NotThrow();
    }
}
