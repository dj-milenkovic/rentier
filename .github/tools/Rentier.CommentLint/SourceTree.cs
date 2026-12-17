using System.Text;

namespace Rentier.CommentLint;

/// <summary>
/// The C# files the ratchet governs: whatever git tracks or would add (so ignored folders such as
/// build output, worktrees and handoff copies stay out), minus the eval fixtures and generated files.
/// </summary>
internal static class SourceTree
{
    private const string EXCLUDED_PREFIX = "evals/";

    public static async Task<IReadOnlyList<string>> FilesAsync(string root, CancellationToken cancellationToken)
    {
        var output = await Git.OutputAsync(
            root,
            ["ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "*.cs"],
            cancellationToken);

        return Encoding.UTF8.GetString(output)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !path.StartsWith(EXCLUDED_PREFIX, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Where(path => File.Exists(Path.Combine(root, path)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<Comment>>> ScanAsync(string root, CancellationToken cancellationToken)
    {
        var result = new SortedDictionary<string, IReadOnlyList<Comment>>(StringComparer.Ordinal);
        foreach (var path in await FilesAsync(root, cancellationToken))
        {
            var file = await FileText.ReadAsync(Path.Combine(root, path), cancellationToken);
            if (!CommentScanner.IsGenerated(file.Text))
            {
                result[path] = CommentScanner.Scan(file.Text);
            }
        }

        return result;
    }
}
