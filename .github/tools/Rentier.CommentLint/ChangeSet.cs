using System.Text;

namespace Rentier.CommentLint;

internal sealed record Change(char Status, string Path);

/// <summary>
/// The C# files that differ between a base commit and the working tree, one entry per path and
/// git status letter. Renames are never detected: git is asked with <c>--no-renames</c>, so a rename
/// arrives as a deletion plus an addition and is judged as such.
/// </summary>
internal static class ChangeSet
{
    public static async Task<IReadOnlyList<Change>> ReadAsync(string root, string sha, CancellationToken cancellationToken)
    {
        var tracked = await Git.OutputAsync(root, ["diff", "--name-status", "-z", "--no-renames", sha, "--", "*.cs"], cancellationToken);
        var untracked = await Git.OutputAsync(root, ["ls-files", "-z", "--others", "--exclude-standard", "--", "*.cs"], cancellationToken);
        return Parse(Encoding.UTF8.GetString(tracked), Encoding.UTF8.GetString(untracked));
    }

    /// <summary>
    /// An added file is allowed only under one of the given directories. Each directory is
    /// repository-relative and ends in <c>/</c>, so <c>src/A/</c> never admits <c>src/AB/x.cs</c>;
    /// a directory without the trailing <c>/</c> admits nothing.
    /// </summary>
    public static bool IsAllowedAdded(Change change, IReadOnlyList<string> directories) =>
        change.Status == 'A'
        && directories.Any(directory => directory.EndsWith('/') && change.Path.StartsWith(directory, StringComparison.Ordinal));

    public static IReadOnlyList<Change> Parse(string nameStatusZ, string untrackedZ)
    {
        var changes = new List<Change>();
        var fields = nameStatusZ.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < fields.Length;)
        {
            var status = fields[i][0];
            var pathCount = status is 'R' or 'C' ? 2 : 1;
            changes.Add(new Change(status, fields[Math.Min(i + pathCount, fields.Length - 1)]));
            i += 1 + pathCount;
        }

        changes.AddRange(untrackedZ.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => new Change('A', path)));
        return changes;
    }

    public static string? Finding(Change change) => change.Status switch
    {
        'M' or 'A' => null,
        'D' => $"deleted file: {change.Path}",
        'T' => $"type changed: {change.Path}",
        'U' => $"unmerged: {change.Path}",
        _ => $"unknown status {change.Status}: {change.Path}",
    };
}
