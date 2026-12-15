using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Rentier.UnitTests.Desktop.Views;

/// <summary>
/// A binding <c>StringFormat</c> formats with the OS culture, and with it the OS calendar: on a
/// Thai, Saudi or Iranian locale <c>{0:yyyy-MM-dd}</c> shows 2569-03-15, 1447-09-26 or 1404-12-24
/// instead of 2026-03-15 (#225). Views show dates through <c>DateOnlyToStringConverter</c>, which
/// uses the Region format setting, always on the Gregorian calendar (#269). Analyzer rules do not
/// read AXAML, so this test is the guard.
/// </summary>
public class XamlDateFormatContractTests
{
    // A StringFormat (up to the end of the attribute) whose {0:...} holds a date or time pattern.
    // The leading "{}" escape contains a '}', so the prefix must not stop at braces.
    private static readonly Regex DATE_STRING_FORMAT =
        new(@"StringFormat=[^""]*?\{0:[^}]*(yyyy|yy|MM|dd|HH|mm|ss)[^}]*\}", RegexOptions.Compiled);

    public static TheoryData<string> AxamlFiles()
    {
        var data = new TheoryData<string>();
        var root = RepositoryFiles.Path("src/Rentier.Desktop");
        foreach (var file in Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                     .Order(StringComparer.Ordinal))
            data.Add(Path.GetRelativePath(RepositoryFiles.Root, file).Replace('\\', '/'));
        return data;
    }

    [Theory]
    [MemberData(nameof(AxamlFiles))]
    public void Axaml_HasNoDateStringFormat(string relativePath)
    {
        var lines = RepositoryFiles.Read(relativePath).Split('\n');

        var offenders = lines
            .Select((line, i) => (line, number: i + 1))
            .Where(l => DATE_STRING_FORMAT.IsMatch(l.line))
            .Select(l => $"{relativePath}:{l.number}: {l.line.Trim()}");

        offenders.Should().BeEmpty(
            "dates in views go through DateOnlyToStringConverter (Region format, Gregorian calendar), "
            + "not a binding StringFormat, which uses the OS calendar");
    }

    // A DateOnlyToStringConverter resource: its key and whether it is marked ForEditing="True".
    private static readonly Regex DATE_CONVERTER_RESOURCE =
        new(@"<\w+:DateOnlyToStringConverter\s+x:Key=""(?<key>\w+)""(?<editing>[^>]*ForEditing=""True"")?", RegexOptions.Compiled);

    [Theory]
    [MemberData(nameof(AxamlFiles))]
    public void Axaml_TwoWayDateBinding_UsesEditingConverter(string relativePath)
    {
        // A two-way date field reads back what it shows; with a two-digit year pattern (dd/MM/yy)
        // 2075 would show as 75 and be saved as 1975, so editing converters always show four digits.
        var xaml = RepositoryFiles.Read(relativePath);
        var displayOnlyKeys = DATE_CONVERTER_RESOURCE.Matches(xaml)
            .Where(m => !m.Groups["editing"].Success)
            .Select(m => m.Groups["key"].Value)
            .ToHashSet(StringComparer.Ordinal);

        var offenders = xaml.Split('\n')
            .Select((line, i) => (line, number: i + 1))
            .Where(l => l.line.Contains("Mode=TwoWay", StringComparison.Ordinal)
                && (l.line.Contains("DateOnlyToStringConverter.Instance", StringComparison.Ordinal)
                    || displayOnlyKeys.Any(key => l.line.Contains($"StaticResource {key}}}", StringComparison.Ordinal))))
            .Select(l => $"{relativePath}:{l.number}: {l.line.Trim()}");

        offenders.Should().BeEmpty("a two-way date binding needs a DateOnlyToStringConverter with ForEditing=\"True\"");
    }

    [Theory]
    [InlineData("Text=\"{Binding FilingDeadline, StringFormat={}{0:yyyy-MM-dd}}\"")]
    [InlineData("Text=\"{Binding Preview.FilingDeadline, StringFormat='{}{0:yyyy-MM-dd}'}\"")]
    [InlineData("Text=\"{Binding At, StringFormat={}{0:HH:mm:ss}}\"")]
    public void Detector_DateStringFormat_IsReported(string xaml)
    {
        // Guards the guard: if the pattern stops recognising date formats, this fails.
        DATE_STRING_FORMAT.IsMatch(xaml).Should().BeTrue();
    }

    [Theory]
    [InlineData("Text=\"{Binding TaxPayableRsd, StringFormat={}{0:N2} RSD}\"")]
    [InlineData("Text=\"{Binding Preview.ExchangeRateValue, StringFormat='{}{0:N4}'}\"")]
    public void Detector_NumberStringFormat_IsNotReported(string xaml)
    {
        DATE_STRING_FORMAT.IsMatch(xaml).Should().BeFalse();
    }
}
