using System.Globalization;
using FluentAssertions;
using Rentier.Application.DTOs;
using Rentier.Application.ReleaseNotes;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public class ReleaseNoteCardsTests
{
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    private static ReleaseNoteDto Note(DateOnly? date, params ReleaseNoteGroupDto[] groups) => new("v1.6.0", date, groups);

    private static ReleaseNoteCard Single(ReleaseNoteDto dto, ILocalizationService? localization = null) =>
        ReleaseNoteCards.From([dto], localization ?? LocalizationService.CreateEnglish(), EnUs).Single();

    [Fact]
    public void From_DatedNote_FormatsDateWithDateDisplay()
    {
        var card = Single(Note(new DateOnly(2026, 12, 25), new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- A")));

        card.PublishedText.Should().Be("12/25/2026");
    }

    [Fact]
    public void From_DatedNote_AccessibleNameUsesTemplate()
    {
        var card = Single(Note(new DateOnly(2026, 12, 25), new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- A")));

        card.AccessibleName.Should().Be("v1.6.0, released 12/25/2026");
    }

    [Fact]
    public void From_UndatedNote_PublishedTextNullAndAccessibleNameIsVersion()
    {
        var card = Single(Note(null, new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- A")));

        card.PublishedText.Should().BeNull();
        card.AccessibleName.Should().Be("v1.6.0");
    }

    [Fact]
    public void From_SerbianDate_UsesDateDisplayForTheCulture()
    {
        var localization = new LocalizationService();
        var sr = CultureInfo.GetCultureInfo("sr-Latn-RS");

        var card = ReleaseNoteCards.From(
            [Note(new DateOnly(2026, 12, 25), new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- A"))], localization, sr).Single();

        card.PublishedText.Should().Be(DateDisplay.Format(new DateOnly(2026, 12, 25), sr));
        card.AccessibleName.Should().Be($"v1.6.0, objavljeno {card.PublishedText}");
    }

    [Theory]
    [InlineData("en", "New", "Fixed", "Improved", "Other")]
    [InlineData("sr-Latn", "Novo", "Ispravljeno", "Poboljšano", "Ostalo")]
    public void From_GroupKinds_MapToLocalizedHeadings(string culture, string n, string f, string i, string o)
    {
        var localization = new LocalizationService();
        localization.SetCulture(culture);
        var dto = Note(null,
            new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- a"),
            new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Fixed, "- b"),
            new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Improved, "- c"),
            new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Other, "- d"));

        var card = Single(dto, localization);

        card.Groups.Select(g => g.Heading).Should().Equal(n, f, i, o);
    }

    [Fact]
    public void From_Ungrouped_HasNoHeading()
    {
        var card = Single(Note(null, new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Ungrouped, "- a")));

        card.Groups.Should().ContainSingle().Which.Heading.Should().BeNull();
    }

    [Fact]
    public void From_KeepsOrderAndMarkdown()
    {
        var cards = ReleaseNoteCards.From(
            [new("v2", null, [new ReleaseNoteGroupDto(ReleaseNoteGroupKind.New, "- x")]), new("v1", null, [new ReleaseNoteGroupDto(ReleaseNoteGroupKind.Fixed, "- y")])],
            LocalizationService.CreateEnglish(),
            EnUs);

        cards.Select(c => (c.Version, c.Groups[0].Markdown)).Should().Equal(("v2", "- x"), ("v1", "- y"));
    }
}
