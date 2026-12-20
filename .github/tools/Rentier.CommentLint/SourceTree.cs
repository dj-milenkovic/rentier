using System.Text;

namespace Rentier.CommentLint;

/// <summary>A baselined file that still exists on disk but that the ratchet no longer reads.</summary>
internal sealed record LeftScope(string Path, string Reason);

/// <summary>
/// The C# files the ratchet governs: whatever git tracks or would add (so ignored folders such as
/// build output, worktrees and handoff copies stay out), minus the eval fixtures and generated files.
/// </summary>
internal static class SourceTree
{
    private const string EXCLUDED_PREFIX = "evals/";

    public static async Task<IReadOnlyList<string>> FilesAsync(string root, CancellationToken cancellationToken) =>
        (await ListedAsync(root, cancellationToken))
            .Where(path => !path.StartsWith(EXCLUDED_PREFIX, StringComparison.Ordinal))
            .ToList();

    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<Comment>>> ScanAsync(string root, CancellationToken cancellationToken)
    {
        var result = new SortedDictionary<string, IReadOnlyList<Comment>>(StringComparer.Ordinal);
        foreach (var path in await FilesAsync(root, cancellationToken))
        {
            var file = await FileText.ReadAsync(Path.Combine(root, path), path, cancellationToken);
            if (!CommentScanner.IsGenerated(file.Text))
            {
                result[path] = CommentScanner.Scan(file.Text);
            }
        }

        return result;
    }

    public static async Task<IReadOnlyList<LeftScope>> LeftScopeAsync(
        string root,
        IEnumerable<string> baselinedPaths,
        IReadOnlyDictionary<string, IReadOnlyList<Comment>> scan,
        CancellationToken cancellationToken)
    {
        var listed = (await ListedAsync(root, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return baselinedPaths
            .Where(path => !scan.ContainsKey(path) && File.Exists(Path.Combine(root, path)))
            .Select(path => new LeftScope(
                path,
                path.StartsWith(EXCLUDED_PREFIX, StringComparison.Ordinal) ? "evals" : listed.Contains(path) ? "generated" : "ignored"))
            .ToList();
    }

    private static async Task<IReadOnlyList<string>> ListedAsync(string root, CancellationToken cancellationToken)
    {
        var output = await Git.OutputAsync(
            root,
            ["ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "*.cs"],
            cancellationToken);

        return Encoding.UTF8.GetString(output)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .Where(path => File.Exists(Path.Combine(root, path)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}
