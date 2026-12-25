using Rentier.Application.DTOs;
using Rentier.Application.ReleaseNotes;

namespace Rentier.UnitTests;

internal static class ReleaseNoteTestData
{
    public static ReleaseNoteDto Note(string version, string markdown, DateOnly? publishedOn = null) =>
        new(version, publishedOn, [new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Ungrouped, markdown)]);
}
