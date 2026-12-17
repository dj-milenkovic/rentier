using System.Globalization;
using System.Text;

namespace Rentier.CommentLint;

internal sealed record AtEntry(string Path, int Line)
{
    public static IReadOnlyList<AtEntry> Parse(IEnumerable<string> lines) =>
        lines
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l =>
            {
                var colon = l.LastIndexOf(':');
                if (colon <= 0 || !int.TryParse(l[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var line) || line < 1)
                {
                    throw new FormatException($"'{l}' is not a path:line entry.");
                }

                return new AtEntry(l[..colon], line);
            })
            .ToList();
}

internal sealed class Commands(string root, TextWriter output, TextWriter error)
{
    private const string BASELINE_FILE = ".github/comment-baseline.json";

    private string BaselinePath => Path.Combine(root, BASELINE_FILE);

    public async Task<int> CheckAsync(CancellationToken cancellationToken)
    {
        if (!await Baseline.HasContentAsync(BaselinePath, cancellationToken))
        {
            await error.WriteLineAsync($"comment-lint: {BASELINE_FILE} is missing or empty. Create it deliberately with \"update --init\".");
            return 1;
        }

        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var baseline = await Baseline.LoadAsync(BaselinePath, cancellationToken);
        var left = await SourceTree.LeftScopeAsync(root, baseline.Keys, scan, cancellationToken);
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

        await ReportLeftScopeAsync(left);
        if (grown.Count > 0 || shrunk.Count > 0 || left.Count > 0)
        {
            return 1;
        }

        await output.WriteLineAsync($"comment-lint: OK ({baseline.Values.Sum()} inline comments remain in the baseline, {baseline.Count} files).");
        return 0;
    }

    public async Task<int> UpdateAsync(bool init, IReadOnlyList<string> only, CancellationToken cancellationToken)
    {
        var exists = await Baseline.HasContentAsync(BaselinePath, cancellationToken);
        if (init && exists)
        {
            await error.WriteLineAsync($"comment-lint: {BASELINE_FILE} already exists; \"update --init\" only creates a missing or empty baseline. Use \"update\" to lower it.");
            return 1;
        }

        if (!init && !exists)
        {
            await error.WriteLineAsync($"comment-lint: {BASELINE_FILE} is missing or empty; refusing to guess it. Create it deliberately with \"update --init\".");
            return 1;
        }

        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var current = Baseline.FromScan(scan);
        var result = current;
        if (!init)
        {
            var baseline = await Baseline.LoadAsync(BaselinePath, cancellationToken);
            var left = await SourceTree.LeftScopeAsync(root, baseline.Keys, scan, cancellationToken);
            if (left.Count > 0)
            {
                await ReportLeftScopeAsync(left);
                return 1;
            }

            bool Affected(string path) => only.Count == 0 || only.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal));
            var affectedBaseline = baseline.Where(e => Affected(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
            var affectedCurrent = current.Where(e => Affected(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
            var raised = Baseline.Compare(affectedBaseline, affectedCurrent).Where(d => d.Current > d.Allowed).ToList();
            if (raised.Count > 0)
            {
                await error.WriteLineAsync("comment-lint: refusing to raise the baseline. Remove these inline comments instead:");
                await ReportAsync(raised, scan);
                return 1;
            }

            result = new SortedDictionary<string, int>(
                baseline.Where(e => !Affected(e.Key)).Concat(affectedCurrent).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
                StringComparer.Ordinal);
        }

        await Baseline.SaveAsync(BaselinePath, result, cancellationToken);
        await output.WriteLineAsync($"comment-lint: baseline written ({result.Values.Sum()} inline comments in {result.Count} files).");
        return 0;
    }

    public async Task<int> ListAsync(CancellationToken cancellationToken)
    {
        foreach (var (path, comments) in await SourceTree.ScanAsync(root, cancellationToken))
        {
            foreach (var comment in comments)
            {
                await output.WriteLineAsync($"{path}\t{comment.Line}\t{comment.Placement}\t{ListText(comment.Text)}");
            }
        }

        return 0;
    }

    public async Task<int> StripAsync(bool allInline, IReadOnlyList<AtEntry> at, CancellationToken cancellationToken)
    {
        var scan = await SourceTree.ScanAsync(root, cancellationToken);
        var selected = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var rejected = await MatchEntriesAsync(at, scan, selected);
        if (rejected > 0)
        {
            await error.WriteLineAsync($"comment-lint: nothing written: {rejected} of {at.Count} entries rejected.");
            return 1;
        }

        var writes = new List<(string Path, string Text, bool HasBom, IReadOnlyList<RemovedComment> Removed)>();
        foreach (var path in (allInline ? scan.Keys : selected.Keys).Order(StringComparer.Ordinal))
        {
            var file = await FileText.ReadAsync(Path.Combine(root, path), path, cancellationToken);
            var result = CommentStripper.Strip(file.Text, allInline, selected.GetValueOrDefault(path) ?? []);
            if (result.Removed.Count == 0)
            {
                continue;
            }

            if (SelfCheckFailure(file.Text, result) is { } failure)
            {
                await error.WriteLineAsync($"comment-lint: self-check failed for {path}: {failure}. Nothing written.");
                return 1;
            }

            writes.Add((path, result.Text, file.HasBom, result.Removed));
        }

        foreach (var (path, text, hasBom, _) in writes)
        {
            await FileText.WriteAsync(Path.Combine(root, path), text, hasBom, CancellationToken.None);
        }

        foreach (var (path, _, _, removed) in writes)
        {
            foreach (var comment in removed)
            {
                await output.WriteLineAsync($"removed\t{path}\t{comment.Line}\t{comment.Placement}\t{ListText(comment.Text)}");
            }
        }

        await output.WriteLineAsync($"comment-lint: removed {writes.Sum(w => w.Removed.Count)} comments in {writes.Count} files; 0 unmatched.");
        return 0;
    }

    public async Task<int> SameCodeAsync(string baseRevision, IReadOnlyList<string> allowAdded, CancellationToken cancellationToken)
    {
        var resolved = await Git.RunAsync(root, ["rev-parse", "--verify", "--quiet", $"{baseRevision}^{{commit}}"], cancellationToken);
        if (resolved.ExitCode != 0)
        {
            throw new GitException($"base revision '{baseRevision}' was not found.");
        }

        var sha = Encoding.UTF8.GetString(resolved.Output).Trim();
        var changes = (await ChangeSet.ReadAsync(root, sha, ["*.cs"], cancellationToken)).OrderBy(c => c.Path, StringComparer.Ordinal).ToList();
        var allowed = allowAdded.Count == 0
            ? []
            : (await ChangeSet.ReadAsync(root, sha, allowAdded, cancellationToken))
                .Where(c => c.Status == 'A' && c.Path.EndsWith(".cs", StringComparison.Ordinal))
                .Select(c => c.Path)
                .ToHashSet(StringComparer.Ordinal);

        int identical = 0, changed = 0, allowedAdded = 0, notAllowed = 0;
        var refused = new Dictionary<char, int> { ['D'] = 0, ['T'] = 0, ['U'] = 0, ['X'] = 0 };
        foreach (var change in changes)
        {
            switch (change.Status)
            {
                case 'M':
                    if (await HasCodeChangeAsync(sha, change.Path, cancellationToken))
                    {
                        changed++;
                    }
                    else
                    {
                        identical++;
                    }

                    break;
                case 'A' when allowed.Contains(change.Path):
                    allowedAdded++;
                    break;
                case 'A':
                    notAllowed++;
                    await error.WriteLineAsync($"comment-lint: added file not allowed: {change.Path}");
                    break;
                default:
                    refused[change.Status is 'D' or 'T' or 'U' ? change.Status : 'X']++;
                    await error.WriteLineAsync($"comment-lint: {ChangeSet.Finding(change)}");
                    break;
            }
        }

        var counts = $"A={allowedAdded} allowed, D={refused['D']}, T={refused['T']}, U={refused['U']}, X={refused['X']}.";
        if (changed + notAllowed + refused.Values.Sum() > 0)
        {
            await error.WriteLineAsync($"comment-lint: NOT the same code as {baseRevision} ({sha[..8]}): M={identical} identical, {changed} changed, {notAllowed} added not allowed, {counts}");
            return 1;
        }

        await output.WriteLineAsync($"comment-lint: same code as {baseRevision} ({sha[..8]}): M={identical} identical, {counts}");
        return 0;
    }

    private static string ListText(string text) => text.Replace("\t", " ").Replace("\r", "").Replace("\n", "\\n");

    internal static string? SelfCheckFailure(string original, StripResult result)
    {
        if (TokenComparer.FirstDifference(original, result.Text) is { } difference)
        {
            return $"code would change at line {difference.Line}";
        }

        var expected = CommentScanner.Scan(original).Select(c => $"{c.Placement}\0{c.Text}").ToList();
        foreach (var removed in result.Removed)
        {
            if (!expected.Remove($"{removed.Placement}\0{removed.Text}"))
            {
                return $"removed comment on line {removed.Line} was not in the original";
            }
        }

        var remaining = CommentScanner.Scan(result.Text).Select(c => $"{c.Placement}\0{c.Text}").ToList();
        return expected.Order(StringComparer.Ordinal).SequenceEqual(remaining.Order(StringComparer.Ordinal))
            ? null
            : "the comments left are not the original ones minus the selected";
    }

    private static bool IsNotAsListed(string path) =>
        path.Contains('\\') || path.StartsWith("./", StringComparison.Ordinal) || Path.IsPathRooted(path);

    private async Task<bool> HasCodeChangeAsync(string sha, string path, CancellationToken cancellationToken)
    {
        var before = FileText.Decode(await Git.OutputAsync(root, ["show", $"{sha}:{path}"], cancellationToken), $"{sha[..8]}:{path}");
        var after = await FileText.ReadAsync(Path.Combine(root, path), path, cancellationToken);
        var found = false;
        var generatedBefore = CommentScanner.IsGenerated(before.Text);
        var generatedAfter = CommentScanner.IsGenerated(after.Text);
        if (generatedBefore != generatedAfter)
        {
            found = true;
            await error.WriteLineAsync($"comment-lint: generated status changed in {path}: {(generatedBefore ? "generated" : "not generated")} -> {(generatedAfter ? "generated" : "not generated")}");
        }

        if (TokenComparer.FirstDifference(before.Text, after.Text) is { } difference)
        {
            found = true;
            await error.WriteLineAsync($"comment-lint: code changed in {path}:{difference.Line}: {difference.Before ?? "(end)"} -> {difference.After ?? "(end)"}");
        }

        return found;
    }

    private async Task<int> MatchEntriesAsync(
        IReadOnlyList<AtEntry> at,
        IReadOnlyDictionary<string, IReadOnlyList<Comment>> scan,
        Dictionary<string, HashSet<int>> selected)
    {
        var seen = new HashSet<AtEntry>();
        var rejected = 0;
        foreach (var entry in at)
        {
            var problem = !seen.Add(entry)
                ? $"duplicate {entry.Path}:{entry.Line}"
                : IsNotAsListed(entry.Path)
                    ? Unmatched(entry, "path not as listed")
                    : !scan.TryGetValue(entry.Path, out var comments)
                        ? Unmatched(entry, "path not in scope")
                        : comments.Count(c => c.Line == entry.Line) switch
                        {
                            0 => Unmatched(entry, "no comment on line"),
                            1 => null,
                            var n => $"ambiguous {entry.Path}:{entry.Line} ({n} comments)",
                        };
            if (problem is null)
            {
                selected.TryAdd(entry.Path, []);
                selected[entry.Path].Add(entry.Line);
                continue;
            }

            rejected++;
            await error.WriteLineAsync($"comment-lint: {problem}");
        }

        return rejected;
    }

    private static string Unmatched(AtEntry entry, string reason) => $"unmatched {entry.Path}:{entry.Line} ({reason})";

    private async Task ReportLeftScopeAsync(IReadOnlyList<LeftScope> left)
    {
        foreach (var file in left)
        {
            await error.WriteLineAsync($"comment-lint: left the ratchet scope: {file.Path} ({file.Reason})");
        }

        if (left.Count > 0)
        {
            await error.WriteLineAsync($"A file leaves the ratchet only by a deliberate, reviewed edit of {BASELINE_FILE}.");
        }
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
}
