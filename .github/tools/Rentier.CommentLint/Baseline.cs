using System.Text.Json;

namespace Rentier.CommentLint;

internal sealed record BaselineDiff(string Path, int Allowed, int Current);

/// <summary>
/// Per-file count of inline comments the repository still tolerates, stored as
/// <c>{ "path": count }</c>. Only counts above zero are recorded.
/// </summary>
internal static class Baseline
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, NewLine = "\n" };

    public static bool HasContent(string path) =>
        File.Exists(path) && !string.IsNullOrWhiteSpace(File.ReadAllText(path));

    public static SortedDictionary<string, int> Load(string path) =>
        HasContent(path)
            ? JsonSerializer.Deserialize<SortedDictionary<string, int>>(File.ReadAllText(path), Json) ?? new(StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

    public static void Save(string path, SortedDictionary<string, int> baseline)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(baseline, Json) + "\n");
    }

    public static SortedDictionary<string, int> FromScan(IReadOnlyDictionary<string, IReadOnlyList<Comment>> scan)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (path, comments) in scan)
        {
            var inline = comments.Count(c => c.Placement == CommentPlacement.Inline);
            if (inline > 0)
            {
                counts[path] = inline;
            }
        }

        return counts;
    }

    public static IReadOnlyList<BaselineDiff> Compare(IReadOnlyDictionary<string, int> baseline, IReadOnlyDictionary<string, int> current) =>
        baseline.Keys.Union(current.Keys)
            .Order(StringComparer.Ordinal)
            .Select(p => new BaselineDiff(p, baseline.GetValueOrDefault(p), current.GetValueOrDefault(p)))
            .Where(d => d.Allowed != d.Current)
            .ToList();
}
