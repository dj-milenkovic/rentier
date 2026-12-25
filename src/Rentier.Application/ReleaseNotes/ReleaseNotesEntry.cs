namespace Rentier.Application.ReleaseNotes;

/// <summary>
/// User-facing notes for one released version, grouped by kind, in English and Serbian (Latin).
/// </summary>
/// <param name="Version">The released version (major.minor.patch).</param>
/// <param name="Groups">The notes, split by group. Record equality compares this list by reference.</param>
/// <param name="PublishedOn">The release date written by the release tooling; <see langword="null"/> when unknown.</param>
public sealed record ReleaseNotesEntry(Version Version, IReadOnlyList<ReleaseNotesGroup> Groups, DateOnly? PublishedOn = null)
{
    /// <summary>An entry with a single ungrouped group, as documents without group markers read.</summary>
    public ReleaseNotesEntry(Version version, string english, string serbian)
        : this(version, [new ReleaseNotesGroup(ReleaseNoteGroupKind.Ungrouped, english, serbian)])
    {
    }

    /// <summary>The version as shown to users, e.g. <c>v1.4.0</c>.</summary>
    public string DisplayVersion => $"v{Version}";

    /// <summary>Whether any group carries notes in at least one language.</summary>
    public bool HasNotes => Groups.Any(g => g.HasNotes);

    /// <summary>The groups that carry notes, in display order.</summary>
    public IReadOnlyList<ReleaseNotesGroup> VisibleGroups =>
        [.. Groups.Where(g => g.HasNotes).OrderBy(g => g.Kind)];
}
