using System.Globalization;
using Rentier.Application.DTOs;
using Rentier.Application.ReleaseNotes;
using Rentier.Desktop.Resources;

namespace Rentier.Desktop.Services;

/// <summary>One version's card in What's new, ready to render.</summary>
/// <param name="Version">The version as shown to users, e.g. <c>v1.6.0</c>.</param>
/// <param name="PublishedText">The localized short release date, or <see langword="null"/> when the version has no date.</param>
/// <param name="AccessibleName">What a screen reader announces for the version line.</param>
/// <param name="Groups">The groups to show, in display order.</param>
public sealed record ReleaseNoteCard(
    string Version, string? PublishedText, string AccessibleName, IReadOnlyList<ReleaseNoteCardGroup> Groups);

/// <summary>One group on a card.</summary>
/// <param name="Heading">The localized group heading, or <see langword="null"/> for notes without a group.</param>
/// <param name="Markdown">The group's notes as Markdown.</param>
public sealed record ReleaseNoteCardGroup(string? Heading, string Markdown);

public static class ReleaseNoteCards
{
    /// <summary>Cards for the current culture's date format.</summary>
    public static IReadOnlyList<ReleaseNoteCard> From(IEnumerable<ReleaseNoteDto> notes, ILocalizationService localization) =>
        From(notes, localization, CultureInfo.CurrentCulture);

    /// <summary>Cards with release dates shown in <paramref name="dateCulture"/>'s short-date format.</summary>
    public static IReadOnlyList<ReleaseNoteCard> From(
        IEnumerable<ReleaseNoteDto> notes, ILocalizationService localization, CultureInfo dateCulture)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(dateCulture);

        return [.. notes.Select(n => ToCard(n, localization, dateCulture))];
    }

    private static ReleaseNoteCard ToCard(ReleaseNoteDto note, ILocalizationService localization, CultureInfo dateCulture)
    {
        var published = note.PublishedOn is { } date ? DateDisplay.Format(date, dateCulture) : null;
        var accessibleName = published is null
            ? note.Version
            : string.Format(CultureInfo.InvariantCulture, localization[nameof(Strings.ReleaseNotes_VersionWithDate_AccessibleName)], note.Version, published);

        return new ReleaseNoteCard(
            note.Version,
            published,
            accessibleName,
            [.. note.Groups.Select(g => new ReleaseNoteCardGroup(Heading(g.Kind, localization), g.Markdown))]);
    }

    private static string? Heading(ReleaseNoteGroupKind kind, ILocalizationService localization) => kind switch
    {
        ReleaseNoteGroupKind.New => localization[nameof(Strings.ReleaseNotes_Group_New)],
        ReleaseNoteGroupKind.Fixed => localization[nameof(Strings.ReleaseNotes_Group_Fixed)],
        ReleaseNoteGroupKind.Improved => localization[nameof(Strings.ReleaseNotes_Group_Improved)],
        ReleaseNoteGroupKind.Other => localization[nameof(Strings.ReleaseNotes_Group_Other)],
        _ => null,
    };
}
