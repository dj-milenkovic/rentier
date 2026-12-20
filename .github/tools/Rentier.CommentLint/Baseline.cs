using System.Text.Json;

namespace Rentier.CommentLint;

internal sealed record BaselineDiff(string Path, int Allowed, int Current);

internal sealed class InvalidBaselineException(string message) : Exception(message);

/// <summary>
/// Per-file count of inline comments the repository still tolerates, stored as
/// <c>{ "path": count }</c>. Only counts above zero are recorded.
/// </summary>
internal static class Baseline
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, NewLine = "\n", AllowDuplicateProperties = false };

    public static async Task<bool> HasContentAsync(string path, CancellationToken cancellationToken) =>
        File.Exists(path) && !string.IsNullOrWhiteSpace(await File.ReadAllTextAsync(path, cancellationToken));

    public static async Task<SortedDictionary<string, int>> LoadAsync(string path, CancellationToken cancellationToken)
    {
        if (!await HasContentAsync(path, cancellationToken))
        {
            return new(StringComparer.Ordinal);
        }

        Dictionary<string, int>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<Dictionary<string, int>>(await File.ReadAllTextAsync(path, cancellationToken), Json);
        }
        catch (JsonException e)
        {
            throw new InvalidBaselineException($"{path} is not a valid baseline: {e.Message}");
        }

        if (entries is null)
        {
            throw new InvalidBaselineException($"{path} is not a valid baseline: expected an object of path to count.");
        }

        foreach (var (key, count) in entries)
        {
            if (key.Contains('\\') || key.StartsWith("./", StringComparison.Ordinal) || count < 1)
            {
                throw new InvalidBaselineException($"{path} is not a valid baseline: entry '{key}': {count} (paths use '/', without a leading './', counts are at least 1).");
            }
        }

        return new SortedDictionary<string, int>(entries, StringComparer.Ordinal);
    }

    public static async Task SaveAsync(string path, SortedDictionary<string, int> baseline, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(baseline, Json) + "\n", cancellationToken);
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
