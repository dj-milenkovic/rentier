using Rentier.CommentLint;

const int USAGE_ERROR = 64;
const int ENVIRONMENT_ERROR = 2;

var usage = """
    Usage: dotnet run --project .github/tools/Rentier.CommentLint -- <command> [--root <dir>]
      check               fail if any file has more inline comments than the baseline allows,
                          or fewer (then the baseline must be tightened with "update")
      update [--init]     rewrite the baseline to the current inline-comment counts (only ever lowers it);
                          --init creates it from scratch and is the only way to start from a missing or empty file
      list                print every comment as TSV: path, line, placement, text
      strip --inline      delete every inline comment in scope
      strip --at <file>   delete the comments starting at the path:line entries listed in <file>
                          (record decisions in docs/adr/ and excuses as issues first; then run "update")
      same-code --base <rev>
                          fail if any C# file modified since <rev> differs in more than comments
    Exit codes: 0 ok, 1 rule violation or code mismatch, 2 environment error (git, base revision), 64 usage.
    """;

string? ValueOf(string option)
{
    var index = Array.IndexOf(args, option);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

if (args.Length == 0 || args[0] is not ("check" or "update" or "list" or "strip" or "same-code"))
{
    Console.Error.WriteLine(usage);
    return USAGE_ERROR;
}

var root = Path.GetFullPath(ValueOf("--root") ?? Directory.GetCurrentDirectory());
var commands = new Commands(root, Console.Out, Console.Error);
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    switch (args[0])
    {
        case "check":
            return await commands.CheckAsync(cancellation.Token);
        case "update":
            return await commands.UpdateAsync(args.Contains("--init"), cancellation.Token);
        case "list":
            return await commands.ListAsync(cancellation.Token);
        case "strip" when args.Contains("--inline") || ValueOf("--at") is not null:
            return await commands.StripAsync(args.Contains("--inline"), ValueOf("--at"), cancellation.Token);
        case "same-code" when ValueOf("--base") is { Length: > 0 } baseRevision && !baseRevision.StartsWith('-'):
            return await commands.SameCodeAsync(baseRevision, cancellation.Token);
        default:
            Console.Error.WriteLine(usage);
            return USAGE_ERROR;
    }
}
catch (GitException e)
{
    Console.Error.WriteLine($"comment-lint: {e.Message}");
    return ENVIRONMENT_ERROR;
}
catch (FormatException e)
{
    Console.Error.WriteLine($"comment-lint: {e.Message}");
    return USAGE_ERROR;
}
catch (FileNotFoundException e)
{
    Console.Error.WriteLine($"comment-lint: {e.Message}");
    return USAGE_ERROR;
}
