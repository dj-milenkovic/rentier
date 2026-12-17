using System.Globalization;
using System.Text;

namespace Rentier.CommentLint;

internal sealed class Commands(string root, TextWriter output, TextWriter error)
{
    private const string BASELINE_FILE = ".github/comment-baseline.json";

    private string BaselinePath => Path.Combine(root, BASELINE_FILE);

    public async Task<int> CheckAsync(CancellationToken cancellationToken)
    {
        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var baseline = Baseline.Load(BaselinePath);
        var diffs = Baseline.Compare(baseline, Baseline.FromScan(scan));
        var grown = diffs.Where(d => d.Current > d.Allowed).ToList();
        var shrunk = diffs.Where(d => d.Current < d.Allowed).ToList();
        if (grown.Count > 0)
        {
            await error.WriteLineAsync("comment-lint: comments are only allowed directly above a type or member declaration.");
            await error.WriteLineAsync("Delete these inline comments: make the code say it (names, types, tests), or record the decision in docs/adr/.");
            await ReportAsync(grown, scan);
        }

        if (shrunk.Count > 0)
        {
            await error.WriteLineAsync("comment-lint: inline comments were removed - lock that in with:");
            await error.WriteLineAsync("  dotnet run --project .github/tools/Rentier.CommentLint -- update");
            foreach (var d in shrunk)
            {
                await error.WriteLineAsync($"  {d.Path}: {d.Allowed} -> {d.Current}");
            }
        }

        if (grown.Count > 0 || shrunk.Count > 0)
        {
            return 1;
        }

        await output.WriteLineAsync($"comment-lint: OK ({baseline.Values.Sum()} inline comments remain in the baseline, {baseline.Count} files).");
        return 0;
    }

    public async Task<int> UpdateAsync(bool init, CancellationToken cancellationToken)
    {
        if (!init && !Baseline.HasContent(BaselinePath))
        {
            await error.WriteLineAsync($"comment-lint: {BASELINE_FILE} is missing or empty; refusing to guess it. Create it deliberately with \"update --init\".");
            return 1;
        }

        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var current = Baseline.FromScan(scan);
        if (!init)
        {
            var raised = Baseline.Compare(Baseline.Load(BaselinePath), current).Where(d => d.Current > d.Allowed).ToList();
            if (raised.Count > 0)
            {
                await error.WriteLineAsync("comment-lint: refusing to raise the baseline. Remove these inline comments instead:");
                await ReportAsync(raised, scan);
                return 1;
            }
        }

        Baseline.Save(BaselinePath, current);
        await output.WriteLineAsync($"comment-lint: baseline written ({current.Values.Sum()} inline comments in {current.Count} files).");
        return 0;
    }

    public async Task<int> ListAsync(CancellationToken cancellationToken)
    {
        foreach (var (path, comments) in await SourceTree.ScanAsync(root, cancellationToken))
        {
            foreach (var comment in comments)
            {
                var text = comment.Text.Replace("\t", " ").Replace("\r", "").Replace("\n", "\\n");
                await output.WriteLineAsync($"{path}\t{comment.Line}\t{comment.Placement}\t{text}");
            }
        }

        return 0;
    }

    public async Task<int> StripAsync(bool allInline, string? atFile, CancellationToken cancellationToken)
    {
        var at = atFile is null
            ? Enumerable.Empty<(string Path, int Line)>().ToLookup(e => e.Path, e => e.Line)
            : ParseAtList(await File.ReadAllLinesAsync(atFile, cancellationToken));
        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var candidates = (allInline ? scan.Keys.Union(at.Select(g => g.Key)) : at.Select(g => g.Key)).Distinct().Order(StringComparer.Ordinal);

        var changed = 0;
        foreach (var path in candidates)
        {
            var full = Path.Combine(root, path);
            if (!File.Exists(full) || !scan.ContainsKey(path))
            {
                await error.WriteLineAsync($"comment-lint: skipped {path} (missing, generated or out of scope)");
                continue;
            }

            var file = await FileText.ReadAsync(full, cancellationToken);
            var stripped = CommentStripper.Strip(file.Text, allInline, at[path].ToHashSet());
            if (stripped != file.Text)
            {
                await FileText.WriteAsync(full, stripped, file.HasBom, cancellationToken);
                changed++;
            }
        }

        await output.WriteLineAsync($"comment-lint: stripped comments in {changed} files.");
        return 0;
    }

    public async Task<int> SameCodeAsync(string baseRevision, CancellationToken cancellationToken)
    {
        var resolved = await Git.RunAsync(root, ["rev-parse", "--verify", "--quiet", $"{baseRevision}^{{commit}}"], cancellationToken);
        if (resolved.ExitCode != 0)
        {
            throw new GitException($"base revision '{baseRevision}' was not found.");
        }

        var sha = Encoding.UTF8.GetString(resolved.Output).Trim();
        var listed = await Git.OutputAsync(root, ["diff", "--name-only", "-z", "--no-renames", "--diff-filter=M", sha, "--", "*.cs"], cancellationToken);
        var paths = Encoding.UTF8.GetString(listed).Split('\0', StringSplitOptions.RemoveEmptyEntries);

        var mismatches = 0;
        foreach (var path in paths)
        {
            var before = FileText.Decode(await Git.OutputAsync(root, ["show", $"{sha}:{path}"], cancellationToken));
            var after = await FileText.ReadAsync(Path.Combine(root, path), cancellationToken);
            var difference = TokenComparer.FirstDifference(before.Text, after.Text);
            if (difference is null)
            {
                continue;
            }

            mismatches++;
            await error.WriteLineAsync($"comment-lint: code changed in {path}:{difference.Line}: {difference.Before ?? "(end)"} -> {difference.After ?? "(end)"}");
        }

        if (mismatches > 0)
        {
            return 1;
        }

        await output.WriteLineAsync($"comment-lint: same code as {baseRevision} ({sha[..8]}) in {paths.Length} modified files.");
        return 0;
    }

    private async Task ReportAsync(IEnumerable<BaselineDiff> diffs, IReadOnlyDictionary<string, IReadOnlyList<Comment>> scan)
    {
        foreach (var d in diffs)
        {
            await error.WriteLineAsync($"  {d.Path}: {d.Current} inline comments (baseline allows {d.Allowed})");
            foreach (var c in scan[d.Path].Where(c => c.Placement == CommentPlacement.Inline))
            {
                await error.WriteLineAsync($"    {d.Path}:{c.Line}  {c.Text.Split('\n')[0].Trim()}");
            }
        }
    }

    private static ILookup<string, int> ParseAtList(IEnumerable<string> lines) =>
        lines
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l =>
            {
                var colon = l.LastIndexOf(':');
                if (colon <= 0 || !int.TryParse(l[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var line))
                {
                    throw new FormatException($"'{l}' is not a path:line entry.");
                }

                return (Path: l[..colon], Line: line);
            })
            .ToLookup(e => e.Path, e => e.Line);
}
