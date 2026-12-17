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
    public static async Task<IReadOnlyList<Change>> ReadAsync(string root, string sha, IReadOnlyList<string> pathspecs, CancellationToken cancellationToken)
    {
        var pathArguments = pathspecs.Prepend("--").ToList();
        var tracked = await Git.OutputAsync(root, ["diff", "--name-status", "-z", "--no-renames", sha, .. pathArguments], cancellationToken);
        var untracked = await Git.OutputAsync(root, ["ls-files", "-z", "--others", "--exclude-standard", .. pathArguments], cancellationToken);
        return Parse(Encoding.UTF8.GetString(tracked), Encoding.UTF8.GetString(untracked));
    }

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
