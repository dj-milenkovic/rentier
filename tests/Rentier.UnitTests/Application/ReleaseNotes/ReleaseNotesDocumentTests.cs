using FluentAssertions;
using Rentier.Application.ReleaseNotes;
using Xunit;

namespace Rentier.UnitTests.Application.ReleaseNotes;

public class ReleaseNotesDocumentTests
{
    private const string TWO_VERSIONS = """
        <!-- header comment with ## v9.9.9 inside is ignored -->

        ## v1.3.1

        ### EN
        - Updates itself.

        ### SR
        - Sam se ažurira.

        ## v1.4.0

        ### EN
        - **Every** download updates itself.
          - Nested detail.

        ### SR
        - **Svaki** paket se sam ažurira.
        """;

    private const string GROUPED = """
        ## v1.6.0
        <!-- published: 2026-12-25 -->

        ### EN
        <!-- group: new -->
        - A
        <!-- group: fixed -->
        - B
        <!-- group: improved -->
        - C
        <!-- group: other -->
        - D

        ### SR
        <!-- group: new -->
        - Ah
        <!-- group: fixed -->
        - Be
        """;

    [Fact]
    public void Parse_TwoVersions_ReturnsNewestFirstWithBothLanguages()
    {
        var entries = ReleaseNotesDocument.Parse(TWO_VERSIONS);

        entries.Select(e => e.DisplayVersion).Should().Equal("v1.4.0", "v1.3.1");
        entries[0].Groups.Should().ContainSingle().Which.Should().BeEquivalentTo(new ReleaseNotesGroup(
            ReleaseNoteGroupKind.Ungrouped,
            "- **Every** download updates itself.\n  - Nested detail.",
            "- **Svaki** paket se sam ažurira."));
    }

    [Fact]
    public void Parse_HtmlComment_IsIgnored()
    {
        ReleaseNotesDocument.Parse(TWO_VERSIONS).Should().NotContain(e => e.Version == new Version(9, 9, 9));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Just some text without any version heading.")]
    public void Parse_NoVersionBlocks_ReturnsEmpty(string? markdown)
    {
        ReleaseNotesDocument.Parse(markdown).Should().BeEmpty();
    }

    [Fact]
    public void Parse_VersionWithoutNotes_IsLeftOut()
    {
        var entries = ReleaseNotesDocument.Parse("## v1.0.0\n\n## v1.1.0\n\n### EN\n- One\n");

        entries.Should().ContainSingle().Which.DisplayVersion.Should().Be("v1.1.0");
    }

    [Fact]
    public void Parse_RepeatedVersion_KeepsFirstBlock()
    {
        var entries = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n- First\n## v1.0.0\n### EN\n- Second\n");

        entries.Should().ContainSingle().Which.Groups.Single().English.Should().Be("- First");
    }

    [Fact]
    public void Parse_CrLfLineEndings_AreNormalised()
    {
        var entries = ReleaseNotesDocument.Parse("## v1.0.0\r\n\r\n### EN\r\n- One\r\n- Two\r\n");

        entries.Single().Groups.Single().English.Should().Be("- One\n- Two");
    }

    [Fact]
    public void Parse_DeeperHeadingsInsideNotes_StayInTheNotes()
    {
        var entries = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n#### Fixes\n- One\n");

        entries.Single().Groups.Single().English.Should().Be("#### Fixes\n- One");
    }

    [Fact]
    public void Format_ThenParse_RoundTrips()
    {
        var original = ReleaseNotesDocument.Parse(TWO_VERSIONS);

        var reparsed = ReleaseNotesDocument.Parse(ReleaseNotesDocument.Format(original));

        reparsed.Should().BeEquivalentTo(original, o => o.WithStrictOrdering());
    }

    [Fact]
    public void Format_WritesNewestFirstAndSkipsEmptyLanguages()
    {
        var text = ReleaseNotesDocument.Format(
        [
            new ReleaseNotesEntry(new Version(1, 0, 0), "- Old", ""),
            new ReleaseNotesEntry(new Version(1, 1, 0), "- New", "- Novo"),
        ]);

        text.Should().Be("## v1.1.0\n\n### EN\n- New\n\n### SR\n- Novo\n\n## v1.0.0\n\n### EN\n- Old\n");
    }

    [Fact]
    public void NewerThan_ReturnsOnlyLaterVersionsNewestFirst()
    {
        var entries = ReleaseNotesDocument.Parse(TWO_VERSIONS);

        ReleaseNotesDocument.NewerThan(entries, new Version(1, 3, 1))
            .Select(e => e.DisplayVersion).Should().Equal("v1.4.0");
        ReleaseNotesDocument.NewerThan(entries, new Version(1, 3)).Should().HaveCount(2);
        ReleaseNotesDocument.NewerThan(entries, new Version(1, 4, 0)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("1.4.0", 1, 4, 0)]
    [InlineData("v1.4.0", 1, 4, 0)]
    [InlineData("V2.0", 2, 0, 0)]
    [InlineData("1.4.0-beta.1", 1, 4, 0)]
    [InlineData("1.4.0+abc123", 1, 4, 0)]
    public void TryParseVersion_ValidText_ReturnsMajorMinorPatch(string text, int major, int minor, int patch)
    {
        ReleaseNotesDocument.TryParseVersion(text, out var version).Should().BeTrue();
        version.Should().Be(new Version(major, minor, patch));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev")]
    [InlineData("v")]
    public void TryParseVersion_InvalidText_ReturnsFalse(string? text)
    {
        ReleaseNotesDocument.TryParseVersion(text, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("sr-Latn", "- Srpski")]
    [InlineData("sr", "- Srpski")]
    [InlineData("en", "- English")]
    [InlineData("de-DE", "- English")]
    public void For_PicksLanguageByCulture(string culture, string expected)
    {
        new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "- English", "- Srpski").For(culture).Should().Be(expected);
    }

    [Fact]
    public void For_PreferredLanguageEmpty_FallsBackToOther()
    {
        new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "- English", " ").For("sr-Latn").Should().Be("- English");
        new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "", "- Srpski").For("en").Should().Be("- Srpski");
    }

    [Fact]
    public void Parse_GroupMarkers_SplitsNotesByGroup()
    {
        var entry = ReleaseNotesDocument.Parse(GROUPED).Single();

        entry.Groups.Select(g => (g.Kind, g.English, g.Serbian)).Should().Equal(
            (ReleaseNoteGroupKind.New, "- A", "- Ah"),
            (ReleaseNoteGroupKind.Fixed, "- B", "- Be"),
            (ReleaseNoteGroupKind.Improved, "- C", ""),
            (ReleaseNoteGroupKind.Other, "- D", ""));
    }

    [Fact]
    public void Parse_PublishedMarker_SetsPublishedOn()
    {
        ReleaseNotesDocument.Parse(GROUPED).Single().PublishedOn.Should().Be(new DateOnly(2026, 12, 25));
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("25.12.2026")]
    [InlineData("")]
    public void Parse_InvalidPublishedDate_LeavesPublishedOnNull(string value)
    {
        var entry = ReleaseNotesDocument.Parse($"## v1.0.0\n<!-- published: {value} -->\n### EN\n- One\n").Single();

        entry.PublishedOn.Should().BeNull();
    }

    [Fact]
    public void Parse_FirstValidPublishedMarkerWins()
    {
        var entry = ReleaseNotesDocument.Parse(
            "## v1.0.0\n<!-- published: nope -->\n<!-- published: 2026-01-02 -->\n<!-- published: 2026-03-04 -->\n### EN\n- One\n").Single();

        entry.PublishedOn.Should().Be(new DateOnly(2026, 1, 2));
    }

    [Fact]
    public void Parse_UnknownGroupKey_MapsToOther()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n<!-- group: security -->\n- One\n").Single();

        entry.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Other);
    }

    [Fact]
    public void Parse_GroupKeyIsCaseInsensitive()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n<!--   group:   FIXED  -->\n- One\n").Single();

        entry.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Fixed);
    }

    [Fact]
    public void Parse_OldFormatWithoutMarkers_ReturnsSingleUngroupedGroupAndNoDate()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n- One\n").Single();

        entry.PublishedOn.Should().BeNull();
        entry.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Ungrouped);
    }

    [Fact]
    public void Parse_ContentBeforeFirstMarker_IsUngrouped()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n- Loose\n<!-- group: new -->\n- Tagged\n").Single();

        entry.Groups.Select(g => (g.Kind, g.English)).Should().Equal(
            (ReleaseNoteGroupKind.Ungrouped, "- Loose"),
            (ReleaseNoteGroupKind.New, "- Tagged"));
    }

    [Fact]
    public void Parse_OtherHtmlComments_StillIgnored()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n<!-- group: new --> trailing\n- One <!-- hidden -->\n").Single();

        entry.Groups.Should().ContainSingle().Which.English.Should().Be("trailing\n- One");
    }

    [Fact]
    public void Parse_MetadataCommentInsideAMultilineComment_IsIgnored()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n- One\n<!-- note\n<!-- group: fixed -->\n-->\n").Single();

        entry.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Ungrouped);
    }

    [Fact]
    public void Parse_MultiLineGroupMarker_IsStrippedLikeAnyOtherComment()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.6.0\n### EN\n<!-- group: new\n-->\n- a\n").Single();

        entry.Groups.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new ReleaseNotesGroup(ReleaseNoteGroupKind.Ungrouped, "- a", ""));
    }

    [Fact]
    public void Parse_MultiLinePublishedMarker_IsStrippedAndSetsNoDate()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.6.0\n<!-- published: 2026-12-25\n-->\n### EN\n- a\n").Single();

        entry.PublishedOn.Should().BeNull();
        entry.Groups.Single().English.Should().Be("- a");
    }

    [Fact]
    public void Parse_MarkerOutsideLanguageSection_IsIgnored()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n<!-- group: fixed -->\n### EN\n- One\n").Single();

        entry.Groups.Should().ContainSingle().Which.Kind.Should().Be(ReleaseNoteGroupKind.Ungrouped);
    }

    [Fact]
    public void Parse_GroupStateIsPerLanguage()
    {
        var entry = ReleaseNotesDocument.Parse("## v1.0.0\n### EN\n<!-- group: fixed -->\n- One\n### SR\n- Jedan\n").Single();

        entry.Groups.Select(g => (g.Kind, g.English, g.Serbian)).Should().Equal(
            (ReleaseNoteGroupKind.Ungrouped, "", "- Jedan"),
            (ReleaseNoteGroupKind.Fixed, "- One", ""));
    }

    [Fact]
    public void Parse_CrLfGroupedDocument_MatchesLf()
    {
        var crlf = ReleaseNotesDocument.Parse(GROUPED.ReplaceLineEndings("\r\n"));

        crlf.Should().BeEquivalentTo(ReleaseNotesDocument.Parse(GROUPED));
    }

    [Fact]
    public void Format_WritesPublishedAndGroupMarkersInKindOrder()
    {
        var entry = new ReleaseNotesEntry(
            new Version(1, 6, 0),
            [
                new ReleaseNotesGroup(ReleaseNoteGroupKind.Other, "- D", "- De"),
                new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "- A", "- Ah"),
            ],
            new DateOnly(2026, 12, 25));

        ReleaseNotesDocument.Format([entry]).Should().Be(
            "## v1.6.0\n<!-- published: 2026-12-25 -->\n\n### EN\n<!-- group: new -->\n- A\n<!-- group: other -->\n- D\n\n" +
            "### SR\n<!-- group: new -->\n- Ah\n<!-- group: other -->\n- De\n");
    }

    [Fact]
    public void Format_UngroupedGroup_WritesNoMarker()
    {
        var entry = new ReleaseNotesEntry(new Version(1, 0, 0), "- One", "");

        ReleaseNotesDocument.Format([entry]).Should().Be("## v1.0.0\n\n### EN\n- One\n");
    }

    [Fact]
    public void Format_ThenParse_RoundTrips_GroupedAndDated()
    {
        var original = ReleaseNotesDocument.Parse(GROUPED);

        var reparsed = ReleaseNotesDocument.Parse(ReleaseNotesDocument.Format(original));

        reparsed.Should().BeEquivalentTo(original, o => o.WithStrictOrdering());
    }

    [Fact]
    public void VisibleGroups_SkipsEmptyAndOrdersByKind()
    {
        var entry = new ReleaseNotesEntry(
            new Version(1, 0, 0),
            [
                new ReleaseNotesGroup(ReleaseNoteGroupKind.Other, "- O", ""),
                new ReleaseNotesGroup(ReleaseNoteGroupKind.Fixed, " ", ""),
                new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "", "- N"),
            ]);

        entry.VisibleGroups.Select(g => g.Kind).Should().Equal(ReleaseNoteGroupKind.New, ReleaseNoteGroupKind.Other);
    }

    [Fact]
    public void HasNotes_AllGroupsEmpty_IsFalse()
    {
        new ReleaseNotesEntry(new Version(1, 0, 0), [new ReleaseNotesGroup(ReleaseNoteGroupKind.New, "", " ")]).HasNotes.Should().BeFalse();
    }
}
