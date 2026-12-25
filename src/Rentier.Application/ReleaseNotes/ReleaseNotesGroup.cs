namespace Rentier.Application.ReleaseNotes;

/// <summary>One group of a version's notes, in English and Serbian (Latin), as Markdown.</summary>
/// <param name="Kind">The group the notes belong to.</param>
/// <param name="English">English notes; may be empty when only Serbian notes exist.</param>
/// <param name="Serbian">Serbian (Latin) notes; may be empty when only English notes exist.</param>
public sealed record ReleaseNotesGroup(ReleaseNoteGroupKind Kind, string English, string Serbian)
{
    /// <summary>Whether the group carries notes in at least one language.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(English) || !string.IsNullOrWhiteSpace(Serbian);

    /// <summary>
    /// The notes for a UI culture: Serbian for any <c>sr</c> culture, English otherwise.
    /// Falls back to the other language when the preferred one is empty, so a group is never
    /// shown blank while it has notes at all.
    /// </summary>
    public string For(string cultureCode)
    {
        var preferSerbian = cultureCode.StartsWith("sr", StringComparison.OrdinalIgnoreCase);
        var preferred = preferSerbian ? Serbian : English;
        var other = preferSerbian ? English : Serbian;
        return string.IsNullOrWhiteSpace(preferred) ? other : preferred;
    }
}
