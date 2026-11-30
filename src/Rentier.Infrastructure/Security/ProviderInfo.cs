namespace Rentier.Infrastructure.Security;

public sealed record ProviderInfo(string ProviderName, string Platform)
{
    public override string ToString() => $"{ProviderName} ({Platform})";
}
