using System.Text;
using System.Text.RegularExpressions;

namespace Rentier.UnitTests.Application.ReleaseNotes;

/// <summary>
/// A frozen copy of the release-notes parser as it shipped at commit c82a59e, used to prove that
/// installed apps still read newer documents. Do not update it to follow the real parser.
/// </summary>
internal static partial class LegacyReleaseNotesDocument
{
    internal sealed record LegacyEntry(string Version, string English, string Serbian);

    public static IReadOnlyList<LegacyEntry> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return [];

        var text = HtmlComment().Replace(markdown.Replace("\r\n", "\n", StringComparison.Ordinal), string.Empty);
        var entries = new List<LegacyEntry>();
        var block = new Block(null);

        foreach (var line in text.Split('\n'))
        {
            var versionHeading = VersionHeading().Match(line);
            if (versionHeading.Success)
            {
                AddIfNew(entries, block.ToEntry());
                block = new Block(versionHeading.Groups["version"].Value.TrimStart('v', 'V'));
                continue;
            }

            block.Read(line);
        }

        AddIfNew(entries, block.ToEntry());
        return entries;
    }

    private static void AddIfNew(List<LegacyEntry> entries, LegacyEntry? entry)
    {
        var hasNotes = entry is not null && (!string.IsNullOrWhiteSpace(entry.English) || !string.IsNullOrWhiteSpace(entry.Serbian));
        if (hasNotes && entries.TrueForAll(e => e.Version != entry!.Version))
            entries.Add(entry!);
    }

    private sealed class Block(string? version)
    {
        private readonly StringBuilder _english = new();
        private readonly StringBuilder _serbian = new();
        private string? _language;

        public void Read(string line)
        {
            var languageHeading = LanguageHeading().Match(line);
            if (languageHeading.Success)
            {
                _language = languageHeading.Groups["lang"].Value.ToUpperInvariant();
                return;
            }

            var notes = _language switch
            {
                "EN" => _english,
                "SR" => _serbian,
                _ => null,
            };

            notes?.Append(line.TrimEnd()).Append('\n');
        }

        public LegacyEntry? ToEntry() =>
            version is null ? null : new LegacyEntry(version, _english.ToString().Trim(), _serbian.ToString().Trim());
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"^##\s+(?<version>v?\d+(\.\d+){1,2}\S*)\s*$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VersionHeading();

    [GeneratedRegex(@"^###\s+(?<lang>EN|SR)\s*$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LanguageHeading();
}
