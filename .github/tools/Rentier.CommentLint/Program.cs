using System.Text.Json;
using Rentier.CommentLint;

const string BaselineFile = ".github/comment-baseline.json";
var usage = """
    Usage: dotnet run --project .github/tools/Rentier.CommentLint -- <command> [--root <dir>]
      check    fail if any file has more inline comments than the baseline allows,
               or fewer (then the baseline must be tightened with "update")
      update   rewrite the baseline to the current inline-comment counts (only ever lowers it)
      list     print every comment as TSV: path, line, placement, text
      strip    --inline           delete every inline comment in the repository
               --at <file>        delete the comments starting at the path:line entries listed in <file>
               (record decisions in docs/adr/ and excuses as issues first; then run "update")
    """;

if (args.Length == 0 || args[0] is not ("check" or "update" or "list" or "strip"))
{
    Console.Error.WriteLine(usage);
    return 64;
}

var rootIndex = Array.IndexOf(args, "--root");
var root = Path.GetFullPath(rootIndex >= 0 && rootIndex + 1 < args.Length ? args[rootIndex + 1] : Directory.GetCurrentDirectory());
var baselinePath = Path.Combine(root, BaselineFile);
var scan = SourceTree.Scan(root);

switch (args[0])
{
    case "list":
        foreach (var (path, comments) in scan)
        {
            foreach (var comment in comments)
            {
                var text = comment.Text.Replace("\t", " ").Replace("\r", "").Replace("\n", "\\n");
                Console.WriteLine($"{path}\t{comment.Line}\t{comment.Placement}\t{text}");
            }
        }

        return 0;

    case "strip":
        {
            var allInline = args.Contains("--inline");
            var atIndex = Array.IndexOf(args, "--at");
            var at = atIndex >= 0 && atIndex + 1 < args.Length
                ? File.ReadAllLines(args[atIndex + 1])
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith('#'))
                    .Select(l => (Path: l[..l.LastIndexOf(':')], Line: int.Parse(l[(l.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture)))
                    .ToLookup(e => e.Path, e => e.Line)
                : Enumerable.Empty<(string Path, int Line)>().ToLookup(e => e.Path, e => e.Line);
            if (!allInline && atIndex < 0)
            {
                Console.Error.WriteLine(usage);
                return 64;
            }

            var changed = 0;
            foreach (var path in scan.Keys.Union(at.Select(g => g.Key)).Distinct())
            {
                var full = Path.Combine(root, path);
                if (!File.Exists(full) || !scan.ContainsKey(path))
                {
                    Console.Error.WriteLine($"comment-lint: skipped {path} (missing or generated)");
                    continue;
                }

                var source = File.ReadAllText(full);
                var stripped = CommentStripper.Strip(source, allInline, at[path].ToHashSet());
                if (stripped != source)
                {
                    File.WriteAllText(full, stripped);
                    changed++;
                }
            }

            Console.WriteLine($"comment-lint: stripped comments in {changed} files.");
            return 0;
        }

    case "update":
        {
            var previous = Baseline.Load(baselinePath);
            var current = Baseline.FromScan(scan);
            var raised = Baseline.Compare(previous, current).Where(d => d.Current > d.Allowed && previous.Count > 0).ToList();
            if (raised.Count > 0)
            {
                Console.Error.WriteLine("comment-lint: refusing to raise the baseline. Remove these inline comments instead:");
                Report(raised, scan);
                return 1;
            }

            Baseline.Save(baselinePath, current);
            Console.WriteLine($"comment-lint: baseline written ({current.Values.Sum()} inline comments in {current.Count} files).");
            return 0;
        }

    default:
        {
            var baseline = Baseline.Load(baselinePath);
            var diffs = Baseline.Compare(baseline, Baseline.FromScan(scan));
            var grown = diffs.Where(d => d.Current > d.Allowed).ToList();
            var shrunk = diffs.Where(d => d.Current < d.Allowed).ToList();
            if (grown.Count > 0)
            {
                Console.Error.WriteLine("comment-lint: comments are only allowed directly above a type or member declaration.");
                Console.Error.WriteLine("Delete these inline comments: make the code say it (names, types, tests), or record the decision in docs/adr/.");
                Report(grown, scan);
            }

            if (shrunk.Count > 0)
            {
                Console.Error.WriteLine("comment-lint: inline comments were removed - lock that in with:");
                Console.Error.WriteLine("  dotnet run --project .github/tools/Rentier.CommentLint -- update");
                foreach (var d in shrunk)
                {
                    Console.Error.WriteLine($"  {d.Path}: {d.Allowed} -> {d.Current}");
                }
            }

            if (grown.Count == 0 && shrunk.Count == 0)
            {
                Console.WriteLine($"comment-lint: OK ({baseline.Values.Sum()} inline comments remain in the baseline).");
                return 0;
            }

            return 1;
        }
}

static void Report(IEnumerable<BaselineDiff> diffs, IReadOnlyDictionary<string, IReadOnlyList<Comment>> scan)
{
    foreach (var d in diffs)
    {
        Console.Error.WriteLine($"  {d.Path}: {d.Current} inline comments (baseline allows {d.Allowed})");
        foreach (var c in scan[d.Path].Where(c => c.Placement == CommentPlacement.Inline))
        {
            Console.Error.WriteLine($"    {d.Path}:{c.Line}  {c.Text.Split('\n')[0].Trim()}");
        }
    }
}

internal static class SourceTree
{
    private static readonly string[] SkippedDirectories = ["bin", "obj", ".git", "graphify-out", "node_modules"];

    public static IReadOnlyDictionary<string, IReadOnlyList<Comment>> Scan(string root)
    {
        var result = new SortedDictionary<string, IReadOnlyList<Comment>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(SkippedDirectories.Contains))
            {
                continue;
            }

            var source = File.ReadAllText(file);
            if (!CommentScanner.IsGenerated(source))
            {
                result[relative] = CommentScanner.Scan(source);
            }
        }

        return result;
    }
}

internal sealed record BaselineDiff(string Path, int Allowed, int Current);

internal static class Baseline
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static SortedDictionary<string, int> Load(string path) =>
        File.Exists(path)
            ? JsonSerializer.Deserialize<SortedDictionary<string, int>>(File.ReadAllText(path), Json) ?? new(StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

    public static void Save(string path, SortedDictionary<string, int> baseline) =>
        File.WriteAllText(path, JsonSerializer.Serialize(baseline, Json) + "\n");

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
