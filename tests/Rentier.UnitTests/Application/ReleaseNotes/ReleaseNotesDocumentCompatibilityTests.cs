using FluentAssertions;
using Rentier.Application.ReleaseNotes;
using Xunit;

namespace Rentier.UnitTests.Application.ReleaseNotes;

public class ReleaseNotesDocumentCompatibilityTests
{
    private const string VERSION_TWO_DOCUMENT = """
        ## v1.6.0
        <!-- published: 2026-12-25 -->

        ### EN
        <!-- group: new -->
        - Export filings to CSV.
        <!-- group: fixed -->
        - The deadline label shows the right date.
        <!-- group: improved -->
        - Reports import faster.
        <!-- group: other -->
        - The app starts faster.

        ### SR
        <!-- group: new -->
        - Izvoz prijava u CSV.
        <!-- group: fixed -->
        - Oznaka roka prikazuje tačan datum.
        <!-- group: improved -->
        - Izveštaji se brže uvoze.
        <!-- group: other -->
        - Program se brže pokreće.

        ## v1.5.0
        <!-- published: 2026-11-03 -->

        ### EN
        <!-- group: fixed -->
        - An older fix.
        """;

    private const string BASE_COMMIT_DOCUMENT = """
        ## v1.3.1

        ### EN
        - Updates itself.

        ### SR
        - Sam se ažurira.

        ## v1.4.0

        ### EN
        - **Every** download updates itself.

        ### SR
        - **Svaki** paket se sam ažurira.
        """;

    [Fact]
    public void LegacyParser_ReadsNewDocument_AsFlatListPerVersion()
    {
        var entries = LegacyReleaseNotesDocument.Parse(VERSION_TWO_DOCUMENT);

        entries[0].English.Should().Be(
            "- Export filings to CSV.\n\n- The deadline label shows the right date.\n\n- Reports import faster.\n\n- The app starts faster.");
    }

    [Fact]
    public void LegacyParser_ReadsNewDocument_NoVersionLostOrMerged()
    {
        var entries = LegacyReleaseNotesDocument.Parse(VERSION_TWO_DOCUMENT);

        entries.Select(e => e.Version).Should().Equal("1.6.0", "1.5.0");
        entries[1].English.Should().Be("- An older fix.");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void LegacyParser_ReadsFormatOutput_VersionsAndFlatText(string lineEnding)
    {
        var written = ReleaseNotesDocument.Format(ReleaseNotesDocument.Parse(VERSION_TWO_DOCUMENT));
        var document = written.Replace("\n", lineEnding, StringComparison.Ordinal);

        var entries = LegacyReleaseNotesDocument.Parse(document);

        entries.Select(e => e.Version).Should().Equal("1.6.0", "1.5.0");
        entries[0].English.Should().Be(
            "- Export filings to CSV.\n\n- The deadline label shows the right date.\n\n- Reports import faster.\n\n- The app starts faster.");
        entries[0].Serbian.Should().Be(
            "- Izvoz prijava u CSV.\n\n- Oznaka roka prikazuje tačan datum.\n\n- Izveštaji se brže uvoze.\n\n- Program se brže pokreće.");
        entries[1].English.Should().Be("- An older fix.");
        entries[1].Serbian.Should().BeEmpty();
        entries.Should().OnlyContain(e => !e.English.Contains("<!--") && !e.Serbian.Contains("<!--"));
    }

    [Fact]
    public void NewParser_ReadsDocumentWrittenAtBaseCommit()
    {
        var entries = ReleaseNotesDocument.Parse(BASE_COMMIT_DOCUMENT);

        entries.Select(e => e.DisplayVersion).Should().Equal("v1.4.0", "v1.3.1");
        entries.Should().OnlyContain(e => e.PublishedOn == null && e.Groups.Count == 1 && e.Groups[0].Kind == ReleaseNoteGroupKind.Ungrouped);
    }
}
