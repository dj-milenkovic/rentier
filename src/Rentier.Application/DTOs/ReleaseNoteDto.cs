using Rentier.Application.ReleaseNotes;

namespace Rentier.Application.DTOs;

/// <summary>One version's release notes in one language.</summary>
/// <param name="Version">The version as shown to users, e.g. <c>v1.4.0</c>.</param>
/// <param name="PublishedOn">The release date, or <see langword="null"/> when the document does not carry one.</param>
/// <param name="Groups">The groups that have notes, in display order.</param>
public sealed record ReleaseNoteDto(string Version, DateOnly? PublishedOn, IReadOnlyList<ReleaseNoteGroupDto> Groups);

/// <summary>One group of a version's notes in one language.</summary>
/// <param name="Kind">The group the notes belong to.</param>
/// <param name="Markdown">The notes as Markdown.</param>
public sealed record ReleaseNoteGroupDto(ReleaseNoteGroupKind Kind, string Markdown);
