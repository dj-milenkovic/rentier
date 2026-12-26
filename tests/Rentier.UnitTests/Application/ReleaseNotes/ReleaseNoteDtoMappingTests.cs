using FluentAssertions;
using Rentier.Application.ReleaseNotes;
using Xunit;

namespace Rentier.UnitTests.Application.ReleaseNotes;

public class ReleaseNoteDtoMappingTests
{
    [Fact]
    public void ToDto_PreferredLanguageEmptyInOneGroup_FallsBackForThatGroupOnly()
    {
        var entry = new ReleaseNotesEntry(
            new Version(1, 0, 0),
            [
                new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "- A", "- Ah"),
                new ReleaseNotesGroup(ReleaseNoteGroupKind.Fixed, "- B", ""),
            ]);

        var dto = entry.ToDto("sr-Latn");

        dto.Groups.Select(g => g.Markdown).Should().Equal("- Ah", "- B");
    }

    [Fact]
    public void ToDto_OldFormatEntry_HasOneUngroupedGroupAndNoDate()
    {
        var dto = new ReleaseNotesEntry(new Version(1, 0, 0), "- One", "").ToDto("en");

        dto.PublishedOn.Should().BeNull();
        dto.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Ungrouped);
    }

    [Fact]
    public void ToDto_EmptyGroups_AreLeftOut()
    {
        var entry = new ReleaseNotesEntry(
            new Version(1, 0, 0),
            [
                new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "", ""),
                new ReleaseNotesGroup(ReleaseNoteGroupKind.Other, "- O", ""),
            ]);

        entry.ToDto("en").Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Other);
    }
}
