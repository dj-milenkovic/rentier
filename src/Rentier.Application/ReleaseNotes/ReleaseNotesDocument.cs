using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rentier.Application.ReleaseNotes;

/// <summary>
/// Reads and writes the release-notes document that ships with every release: inside the app
/// build (Settings → What's new) and inside the update package (the update bar's What's new).
/// The release workflow writes it from the "## Release note" sections of merged PR descriptions.
/// </summary>
/// <remarks>
/// Format, one block per version, newest first:
/// <code>
/// ## v1.6.0
/// &lt;!-- published: 2026-12-25 --&gt;
///
/// ### EN
/// &lt;!-- group: new --&gt;
/// - English notes (Markdown)
/// &lt;!-- group: fixed --&gt;
/// - More English notes
///
/// ### SR
/// &lt;!-- group: new --&gt;
/// - Serbian (Latin) notes (Markdown)
/// </code>
/// Two kinds of metadata live in HTML comments that fill a whole line: <c>published: yyyy-MM-dd</c>
/// anywhere in a version block (the first valid one wins; an invalid date means no date), and
/// <c>group: new|fixed|improved|other</c> inside a language section (an unknown key means
/// <c>other</c>; notes before the first marker are <see cref="ReleaseNoteGroupKind.Ungrouped"/>).
/// All other HTML comments are ignored. Unknown headings inside a version are kept as part of the
/// current language's Markdown, so the notes themselves may use level-4+ headings.
/// <para>
/// Compatibility: the version heading is unchanged and the metadata is hidden in comments, so a
/// parser that predates the markers reads a grouped document as one flat list per version, with
/// no date. A document without markers reads here as a single ungrouped group with no date.
/// </para>
/// </remarks>
public static partial class ReleaseNotesDocument
{
    /// <summary>How many released versions the document covers (the newest one included).</summary>
    public const int MAX_VERSIONS = 10;

    private const string ENGLISH = "EN";
    private const string SERBIAN = "SR";
    private const string PUBLISHED_KEY = "published";
    private const string DATE_FORMAT = "yyyy-MM-dd";

    private static readonly Dictionary<string, ReleaseNoteGroupKind> GroupKinds = new()
    {
        ["new"] = ReleaseNoteGroupKind.New,
        ["fixed"] = ReleaseNoteGroupKind.Fixed,
        ["improved"] = ReleaseNoteGroupKind.Improved,
        ["other"] = ReleaseNoteGroupKind.Other,
    };

    /// <summary>Parses a document. Never throws: unreadable input yields no entries.</summary>
    /// <returns>Entries with notes, newest version first; a repeated version keeps its first block.</returns>
    public static IReadOnlyList<ReleaseNotesEntry> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return [];

        var text = StripComments(markdown.Replace("\r\n", "\n", StringComparison.Ordinal));
        var entries = new List<ReleaseNotesEntry>();
        var block = new VersionBlock(null);

        foreach (var line in text.Split('\n'))
        {
            var versionHeading = VersionHeading().Match(line);
            if (versionHeading.Success)
            {
                AddIfNew(entries, block.ToEntry());
                block = new VersionBlock(TryParseVersion(versionHeading.Groups["version"].Value, out var parsed) ? parsed : null);
                continue;
            }

            block.Read(line);
        }

        AddIfNew(entries, block.ToEntry());
        return [.. entries.OrderByDescending(e => e.Version)];
    }

    /// <summary>Writes entries in the document format, newest first. Entries without notes are left out.</summary>
    public static string Format(IEnumerable<ReleaseNotesEntry> entries)
    {
        var sb = new StringBuilder();
        foreach (var entry in entries.Where(e => e.HasNotes).OrderByDescending(e => e.Version))
        {
            if (sb.Length > 0)
                sb.Append('\n');

            sb.Append(CultureInfo.InvariantCulture, $"## {entry.DisplayVersion}\n");
            if (entry.PublishedOn is { } published)
                sb.Append(CultureInfo.InvariantCulture, $"<!-- published: {published:yyyy-MM-dd} -->\n");

            var groups = entry.VisibleGroups;
            AppendSection(sb, ENGLISH, groups.Select(g => (g.Kind, Notes: g.English)));
            AppendSection(sb, SERBIAN, groups.Select(g => (g.Kind, Notes: g.Serbian)));
        }

        return sb.ToString();
    }

    /// <summary>The entries for versions newer than <paramref name="installed"/>, newest first.</summary>
    public static IReadOnlyList<ReleaseNotesEntry> NewerThan(IEnumerable<ReleaseNotesEntry> entries, Version installed) =>
        [.. entries.Where(e => e.Version > Normalize(installed)).OrderByDescending(e => e.Version)];

    /// <summary>
    /// Parses <c>1.4.0</c>, <c>v1.4.0</c>, <c>1.4.0-beta.1</c> or <c>1.4.0+sha</c> to
    /// major.minor.patch. Pre-release and build suffixes are ignored.
    /// </summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var core = text.Trim().TrimStart('v', 'V');
        var suffix = core.IndexOfAny(['-', '+']);
        if (suffix >= 0)
            core = core[..suffix];

        if (!Version.TryParse(core, out var parsed))
            return false;

        version = Normalize(parsed);
        return true;
    }

    // "1.4" and "1.4.0" must compare equal; Version treats a missing build part as -1.
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    // A repeated version keeps its first block; a version without notes is left out.
    private static void AddIfNew(List<ReleaseNotesEntry> entries, ReleaseNotesEntry? entry)
    {
        if (entry is { HasNotes: true } && entries.TrueForAll(e => e.Version != entry.Version))
            entries.Add(entry);
    }

    private static string StripComments(string text) =>
        HtmlComment().Replace(text, match => !match.Value.Contains('\n') && FillsWholeLine(text, match) && Metadata().IsMatch(match.Value) ? match.Value : string.Empty);

    private static bool FillsWholeLine(string text, Match match)
    {
        var start = match.Index;
        var end = match.Index + match.Length;
        var lineStart = start == 0 || text[start - 1] == '\n';
        var lineEnd = end;
        while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t')
            lineEnd++;

        return lineStart && (lineEnd == text.Length || text[lineEnd] == '\n');
    }

    /// <summary>The lines under one version heading, split by language and group.</summary>
    private sealed class VersionBlock(Version? version)
    {
        private readonly Dictionary<(string Language, ReleaseNoteGroupKind Kind), StringBuilder> _notes = [];
        private string? _language;
        private ReleaseNoteGroupKind _group = ReleaseNoteGroupKind.Ungrouped;
        private DateOnly? _publishedOn;

        public void Read(string line)
        {
            var metadata = Metadata().Match(line.Trim());
            if (metadata.Success && ReadMetadata(metadata.Groups["key"].Value, metadata.Groups["value"].Value))
                return;

            var languageHeading = LanguageHeading().Match(line);
            if (languageHeading.Success)
            {
                _language = languageHeading.Groups["lang"].Value.ToUpperInvariant();
                _group = ReleaseNoteGroupKind.Ungrouped;
                return;
            }

            if (_language is null)
                return;

            if (!_notes.TryGetValue((_language, _group), out var notes))
                _notes[(_language, _group)] = notes = new StringBuilder();

            notes.Append(line.TrimEnd()).Append('\n');
        }

        /// <summary>The block as an entry, or <see langword="null"/> when its heading had no valid version.</summary>
        public ReleaseNotesEntry? ToEntry()
        {
            if (version is null)
                return null;

            var groups = Enum.GetValues<ReleaseNoteGroupKind>()
                .Select(kind => new ReleaseNotesGroup(kind, Text(ENGLISH, kind), Text(SERBIAN, kind)))
                .Where(g => g.HasNotes)
                .ToList();
            return new ReleaseNotesEntry(version, groups, _publishedOn);
        }

        private bool ReadMetadata(string key, string value)
        {
            if (string.Equals(key, PUBLISHED_KEY, StringComparison.OrdinalIgnoreCase))
            {
                if (_publishedOn is null && DateOnly.TryParseExact(value, DATE_FORMAT, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    _publishedOn = date;

                return true;
            }

            if (_language is null)
                return true;

            _group = GroupKinds.GetValueOrDefault(value.ToLowerInvariant(), ReleaseNoteGroupKind.Other);
            return true;
        }

        private string Text(string language, ReleaseNoteGroupKind kind) =>
            _notes.TryGetValue((language, kind), out var notes) ? notes.ToString().Trim() : string.Empty;
    }

    private static void AppendSection(StringBuilder sb, string language, IEnumerable<(ReleaseNoteGroupKind Kind, string Notes)> groups)
    {
        var present = groups.Where(g => !string.IsNullOrWhiteSpace(g.Notes)).ToList();
        if (present.Count == 0)
            return;

        sb.Append(CultureInfo.InvariantCulture, $"\n### {language}\n");
        foreach (var (kind, notes) in present)
        {
            if (kind != ReleaseNoteGroupKind.Ungrouped)
                sb.Append(CultureInfo.InvariantCulture, $"<!-- group: {GroupKinds.First(p => p.Value == kind).Key} -->\n");

            sb.Append(notes.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
            sb.Append('\n');
        }
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"^<!--[ \t]*(?<key>published|group)[ \t]*:[ \t]*(?<value>[^>]*?)[ \t]*-->$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Metadata();

    [GeneratedRegex(@"^##\s+(?<version>v?\d+(\.\d+){1,2}\S*)\s*$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VersionHeading();

    [GeneratedRegex(@"^###\s+(?<lang>EN|SR)\s*$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LanguageHeading();
}
