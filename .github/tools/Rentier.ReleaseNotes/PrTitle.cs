using System.Text.RegularExpressions;
using Rentier.Application.ReleaseNotes;

namespace Rentier.ReleaseNotes;

/// <summary>
/// Decides from a Conventional Commits PR title whether users will notice the change, and so
/// whether the PR needs a release note.
/// </summary>
/// <remarks>
/// User-facing: <c>feat</c>, <c>fix</c> and <c>perf</c>, unless every scope is internal, e.g.
/// <c>fix(ci): …</c> or <c>feat(deps): …</c>. Every other type (<c>chore</c>, <c>ci</c>,
/// <c>refactor</c>, <c>test</c>, <c>docs</c>, …) is internal.
/// </remarks>
public static partial class PrTitle
{
    /// <summary>Scopes that mark a feat/fix/perf as invisible to users.</summary>
    public static readonly IReadOnlySet<string> InternalScopes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "build", "ci", "claude", "deps", "dev", "docs", "release", "test", "tests",
        };

    private static readonly HashSet<string> UserFacingTypes = new(StringComparer.Ordinal) { "feat", "fix", "perf" };

    /// <summary>Whether a PR with this title must carry a release note.</summary>
    public static bool IsUserFacing(string? title)
    {
        var match = Header().Match(title ?? string.Empty);
        if (!match.Success || !UserFacingTypes.Contains(match.Groups["type"].Value))
            return false;

        var scopes = match.Groups["scope"].Value
            .Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return scopes.Length == 0 || !scopes.All(InternalScopes.Contains);
    }

    /// <summary>
    /// The What's new group a PR's note belongs under: <c>feat</c> is New, <c>fix</c> is Fixed,
    /// <c>perf</c> is Improved, and any other type or an unparsable title is Other. Scopes and
    /// the breaking <c>!</c> do not matter, because a note on a PR was written on purpose.
    /// </summary>
    public static ReleaseNoteGroupKind GroupOf(string? title) =>
        Header().Match(title ?? string.Empty) is { Success: true } match
            ? match.Groups["type"].Value switch
            {
                "feat" => ReleaseNoteGroupKind.New,
                "fix" => ReleaseNoteGroupKind.Fixed,
                "perf" => ReleaseNoteGroupKind.Improved,
                _ => ReleaseNoteGroupKind.Other,
            }
            : ReleaseNoteGroupKind.Other;

    [GeneratedRegex(@"^(?<type>[a-z]+)(\((?<scope>[^)]*)\))?!?:", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
