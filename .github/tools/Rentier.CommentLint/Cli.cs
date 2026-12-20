namespace Rentier.CommentLint;

/// <summary>
/// Command-line front end: parses arguments, finds the repository root, runs a command and maps
/// every failure to one of four exit codes (0 ok, 1 rule violation, 2 environment, 64 usage).
/// </summary>
internal static class Cli
{
    private const int OK = 0;
    private const int ENVIRONMENT_ERROR = 2;
    private const int USAGE_ERROR = 64;

    private const string USAGE = """
        Usage: dotnet run --project .github/tools/Rentier.CommentLint -- <command> [options]
          check                 fail if any file has more inline comments than the baseline allows,
                                or fewer (then lock the removal in with "update")
          update [--only <prefix>]...
                                lower the baseline to the current counts; it never raises one.
                                --only limits the rewrite to paths starting with a prefix and keeps the rest
          update --init         create a missing or empty baseline; refused when one exists
          list                  print every comment as TSV: path, line, placement, text
          strip --inline        delete every inline comment in scope
          strip --at <file>     delete exactly the comments listed in <file>, one path:line per comment as
                                "list" prints it (every line of a // block; blank and # lines are ignored);
                                an unmatched, ambiguous or duplicate entry stops it before anything is written
          same-code --base <rev> [--allow-added <dir>]...
                                fail unless every C# file changed since <rev> differs only in comments;
                                added files fail unless under an --allow-added directory (repository-relative,
                                as git prints it; no wildcards or pathspec magic); deleted, renamed,
                                type-changed and unmerged files always fail
        Every command accepts --root <dir>: any directory inside the repository (default: the current one).
        Exit codes: 0 ok, 1 rule violation or refusal, 2 environment error (git, revision, root, invalid
        UTF-8, malformed baseline, I/O), 64 usage.
        """;

    private sealed class UsageException(string message) : Exception(message);

    private sealed record Command(string[] Flags, string[] Singles, string[] Repeated);

    private sealed record Arguments(string Name, HashSet<string> Flags, Dictionary<string, string> Singles, Dictionary<string, List<string>> Repeated);

    private static readonly Dictionary<string, Command> Commands = new(StringComparer.Ordinal)
    {
        ["check"] = new([], ["--root"], []),
        ["list"] = new([], ["--root"], []),
        ["update"] = new(["--init"], ["--root"], ["--only"]),
        ["strip"] = new(["--inline"], ["--root", "--at"], []),
        ["same-code"] = new([], ["--root", "--base"], ["--allow-added"]),
    };

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        Arguments parsed;
        IReadOnlyList<AtEntry> at = [];
        try
        {
            parsed = Parse(args);
            if (parsed.Singles.TryGetValue("--at", out var atFile))
            {
                at = await ReadAtListAsync(atFile, cancellationToken);
            }
        }
        catch (Exception e) when (e is UsageException or FormatException)
        {
            return await UsageErrorAsync(error, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            await error.WriteLineAsync($"comment-lint: {e.Message}");
            return ENVIRONMENT_ERROR;
        }

        try
        {
            var directory = Path.GetFullPath(parsed.Singles.GetValueOrDefault("--root") ?? Directory.GetCurrentDirectory());
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException($"--root directory not found: {directory}");
            }

            var root = await Git.ShowTopLevelAsync(directory, cancellationToken);
            var commands = new Commands(root, output, error);
            return parsed.Name switch
            {
                "check" => await commands.CheckAsync(cancellationToken),
                "list" => await commands.ListAsync(cancellationToken),
                "update" => await commands.UpdateAsync(parsed.Flags.Contains("--init"), parsed.Repeated.GetValueOrDefault("--only") ?? [], cancellationToken),
                "strip" => await commands.StripAsync(parsed.Flags.Contains("--inline"), at, cancellationToken),
                _ => await commands.SameCodeAsync(parsed.Singles["--base"], AllowedDirectories(root, parsed.Repeated.GetValueOrDefault("--allow-added") ?? []), cancellationToken),
            };
        }
        catch (UsageException e)
        {
            return await UsageErrorAsync(error, e.Message);
        }
        catch (Exception e) when (e is GitException or InvalidSourceException or InvalidBaselineException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            await error.WriteLineAsync($"comment-lint: {e.Message}");
            return ENVIRONMENT_ERROR;
        }
    }

    private static async Task<int> UsageErrorAsync(TextWriter error, string message)
    {
        await error.WriteLineAsync($"comment-lint: {message}");
        await error.WriteLineAsync(USAGE);
        return USAGE_ERROR;
    }

    private static async Task<IReadOnlyList<AtEntry>> ReadAtListAsync(string atFile, CancellationToken cancellationToken)
    {
        if (!File.Exists(atFile))
        {
            throw new UsageException($"--at file not found: {atFile}");
        }

        return AtEntry.Parse(await File.ReadAllLinesAsync(atFile, cancellationToken));
    }

    private static Arguments Parse(string[] args)
    {
        if (args.Length == 0 || !Commands.TryGetValue(args[0], out var command))
        {
            throw new UsageException(args.Length == 0 ? "no command given." : $"unknown command '{args[0]}'.");
        }

        var flags = new HashSet<string>(StringComparer.Ordinal);
        var singles = new Dictionary<string, string>(StringComparer.Ordinal);
        var repeated = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            if (command.Flags.Contains(option))
            {
                if (!flags.Add(option))
                {
                    throw new UsageException($"{option} was given twice.");
                }

                continue;
            }

            var isSingle = command.Singles.Contains(option);
            if (!isSingle && !command.Repeated.Contains(option))
            {
                throw new UsageException($"unknown option or argument '{option}' for '{args[0]}'.");
            }

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"{option} needs a value.");
            }

            var value = args[++i];
            if (isSingle)
            {
                if (!singles.TryAdd(option, value))
                {
                    throw new UsageException($"{option} was given twice.");
                }
            }
            else if (!repeated.TryAdd(option, [value]))
            {
                repeated[option].Add(value);
            }
        }

        Validate(args[0], flags, singles, repeated);
        return new Arguments(args[0], flags, singles, repeated);
    }

    private static void Validate(string name, HashSet<string> flags, Dictionary<string, string> singles, Dictionary<string, List<string>> repeated)
    {
        if (singles.GetValueOrDefault("--root")?.Length == 0)
        {
            throw new UsageException("--root needs a non-empty directory.");
        }

        switch (name)
        {
            case "update" when flags.Contains("--init") && repeated.ContainsKey("--only"):
                throw new UsageException("--init and --only cannot be combined: --init only creates a missing baseline.");
            case "update" when repeated.GetValueOrDefault("--only")?.Any(p => p.Length == 0 || p.Contains('\\') || p.StartsWith("./", StringComparison.Ordinal)) == true:
                throw new UsageException("--only takes a repository-relative path prefix with '/' separators, as \"list\" prints paths.");
            case "same-code" when repeated.GetValueOrDefault("--allow-added")?.FirstOrDefault(v => !IsRepositoryRelativeDirectory(v)) is { } invalid:
                throw AllowAddedUsage(invalid);
            case "strip" when flags.Contains("--inline") == singles.ContainsKey("--at"):
                throw new UsageException("strip needs exactly one of --inline or --at <file>.");
            case "same-code" when !singles.TryGetValue("--base", out var baseRevision) || baseRevision.Length == 0 || baseRevision.StartsWith('-'):
                throw new UsageException("same-code needs --base <rev>.");
        }
    }

    /// <summary>
    /// A value spelled the way git prints paths, so it can only ever name one subtree: no pathspec
    /// magic, wildcards, parent or root references, and never the whole repository.
    /// </summary>
    private static bool IsRepositoryRelativeDirectory(string value) =>
        value.Length > 0
        && value != "."
        && value[0] is not ('/' or ':')
        && !value.StartsWith("./", StringComparison.Ordinal)
        && !Path.IsPathRooted(value)
        && value.IndexOfAny(['\\', '*', '?', '[', ']']) < 0
        && !value.Split('/').Contains("..");

    private static List<string> AllowedDirectories(string root, IReadOnlyList<string> values) =>
        values
            .Select(value => NamesExistingDirectory(root, value.EndsWith('/') ? value[..^1] : value)
                ? (value.EndsWith('/') ? value : value + "/")
                : throw AllowAddedUsage(value))
            .ToList();

    /// <summary>
    /// Every segment must be the exact (ordinal) name of an existing directory entry. A plain existence
    /// check would also accept spellings git never prints: <c>src//sub</c>, <c>src/./sub</c>, and on
    /// Windows <c>src.</c>, <c>src </c>, <c>src::$INDEX_ALLOCATION</c>, another letter case, or a blank
    /// that resolves to the root.
    /// </summary>
    private static bool NamesExistingDirectory(string root, string path)
    {
        var directory = root;
        foreach (var segment in path.Split('/'))
        {
            var match = Directory.EnumerateDirectories(directory)
                .FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), segment, StringComparison.Ordinal));
            if (match is null)
            {
                return false;
            }

            directory = match;
        }

        return true;
    }

    private static UsageException AllowAddedUsage(string value) =>
        new($"--allow-added needs a repository-relative directory: '{value}'");
}
