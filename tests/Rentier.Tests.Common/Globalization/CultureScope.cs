using System.Globalization;

namespace Rentier.Tests.Common.Globalization;

/// <summary>
/// Runs a test under another <see cref="CultureInfo.CurrentCulture"/> and restores the original on
/// <see cref="Dispose"/>. Create it with <c>using</c> inside the test method: the current culture
/// flows with the async context, so the change stays in that test and does not reach tests running
/// in parallel. Do not create it in a constructor or fixture, and never set
/// <see cref="CultureInfo.DefaultThreadCurrentCulture"/>, which is process-wide.
/// </summary>
public sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _original;

    public CultureScope(string cultureName)
    {
        _original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(cultureName);
    }

    public void Dispose() => CultureInfo.CurrentCulture = _original;
}
