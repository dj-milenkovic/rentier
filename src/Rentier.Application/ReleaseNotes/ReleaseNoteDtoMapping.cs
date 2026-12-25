using Rentier.Application.DTOs;

namespace Rentier.Application.ReleaseNotes;

public static class ReleaseNoteDtoMapping
{
    /// <summary>
    /// The entry in one UI language: only groups that have notes, each falling back to the
    /// other language when the preferred one is empty.
    /// </summary>
    public static ReleaseNoteDto ToDto(this ReleaseNotesEntry entry, string cultureCode)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(cultureCode);

        return new ReleaseNoteDto(
            entry.DisplayVersion,
            entry.PublishedOn,
            [.. entry.VisibleGroups.Select(g => new ReleaseNoteGroupDto(g.Kind, g.For(cultureCode)))]);
    }
}
