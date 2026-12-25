namespace Rentier.Application.ReleaseNotes;

/// <summary>
/// Which section of a version's notes a note belongs to. The numeric order is the display order.
/// <see cref="Ungrouped"/> holds notes from documents written without group markers and is never
/// written as a marker.
/// </summary>
public enum ReleaseNoteGroupKind
{
    Ungrouped = 0,
    New = 1,
    Fixed = 2,
    Improved = 3,
    Other = 4,
}
