using System.Text.RegularExpressions;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

internal static partial class NbsFixtures
{
    internal const string Middle20240115 = "nbs-middle-2024-01-15";
    internal const string Middle20240113 = "nbs-middle-2024-01-13";
    internal const string Middle20240112 = "nbs-middle-2024-01-12";
    internal const string Middle20240215 = "nbs-middle-2024-02-15";
    internal const string Middle20240214 = "nbs-middle-2024-02-14";
    internal const string Refused20310101 = "nbs-refused-2031-01-01";
    internal const string Refused19900101 = "nbs-refused-1990-01-01";
    internal const string ErrorPage = "nbs-error-page";

    internal static string Load(string name)
    {
        var resource = $"Rentier.Infrastructure.Tests.ExchangeRates.Fixtures.{name}.html";
        using var stream = typeof(NbsFixtures).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Fixture not found: {resource}");
        return new StreamReader(stream).ReadToEnd();
    }

    internal static string WithHeadingDate(string html, string heading)
        => HeadingDate().Replace(html, heading);

    internal static string WithEchoedDate(string html, string date)
        => EchoedDate().Replace(html, $"${{1}}{date}${{2}}");

    [GeneratedRegex(@"(?<=<center><h6>)[^<]*\d{1,2}\.\d{1,2}\.\d{4}\.[^<]*(?=</h6>)")]
    private static partial Regex HeadingDate();

    [GeneratedRegex("""(id="Date" name="Date" value=")[^"]*(")""")]
    private static partial Regex EchoedDate();
}
