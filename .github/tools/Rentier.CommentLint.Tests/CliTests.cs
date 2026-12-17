using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class CliTests
{
    private const string WITH_INLINE_COMMENT = "class C\n{\n    int _f = 1; // trailing\n}\n";
    private const string BASELINE_FILE = ".github/comment-baseline.json";

    [Fact]
    public async Task Cli_RunFromSubdirectory_UsesRepositoryRoot()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        (await RunAsync("update", "--init", "--root", repo.Root)).Exit.Should().Be(0);

        var (exit, output, _) = await RunAsync("check", "--root", Path.Combine(repo.Root, "src"));

        exit.Should().Be(0);
        output.Should().Contain("OK (1 inline comments remain in the baseline, 1 files)");
    }

    [Fact]
    public async Task Cli_RootDoesNotExist_ReturnsEnvironmentError()
    {
        using var repo = await TempRepo.CreateAsync();

        var (exit, _, error) = await RunAsync("check", "--root", Path.Combine(repo.Root, "no-such-dir"));

        exit.Should().Be(2);
        error.Should().Contain("no-such-dir");
    }

    [Fact]
    public async Task Cli_MalformedBaselineJson_ReturnsEnvironmentError()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        repo.Write(BASELINE_FILE, "{ not json");

        var (exit, _, error) = await RunAsync("check", "--root", repo.Root);

        exit.Should().Be(2);
        error.Should().Contain(BASELINE_FILE);
    }

    [Theory]
    [InlineData("check", "--bogus")]
    [InlineData("check", "extra")]
    [InlineData("list", "--init")]
    [InlineData("frobnicate")]
    [InlineData("update", "--only")]
    [InlineData("update", "--only", "--init")]
    [InlineData("update", "--only", "a\\b")]
    [InlineData("same-code", "--base")]
    [InlineData("same-code", "--base", "-x")]
    [InlineData("same-code", "--base", "HEAD", "--allow-added")]
    [InlineData("same-code", "--allow-added", "src/")]
    [InlineData("same-code", "--base", "HEAD", "--base", "HEAD")]
    [InlineData("strip")]
    [InlineData("strip", "--at")]
    [InlineData("strip", "--inline", "--bogus")]
    [InlineData("check", "--root")]
    [InlineData("check", "--root", "a", "--root", "b")]
    [InlineData("check", "--root", "")]
    [InlineData("same-code", "--base", "HEAD", "--allow-added", "")]
    public async Task Cli_UnknownOptionOrMissingValue_ReturnsUsageError(params string[] args)
    {
        var (exit, _, error) = await RunAsync(args);

        exit.Should().Be(64);
        error.Should().Contain("Usage:");
    }

    [Fact]
    public async Task Cli_NoArguments_ReturnsUsageError()
    {
        var (exit, _, error) = await RunAsync();

        exit.Should().Be(64);
        error.Should().Contain("Usage:");
    }

    [Fact]
    public async Task Update_InitWithOnly_ReturnsUsageError()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        var (exit, _, _) = await RunAsync("update", "--init", "--only", "src/", "--root", repo.Root);

        exit.Should().Be(64);
        File.Exists(Path.Combine(repo.Root, BASELINE_FILE)).Should().BeFalse();
    }

    [Fact]
    public async Task Strip_InlineAndAtTogether_ReturnsUsageError()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        repo.Write("at.txt", "src/C.cs:3\n");
        var before = repo.ReadBytes("src/C.cs");

        var (exit, _, _) = await RunAsync("strip", "--inline", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(64);
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Cli_AtFileMissing_ReturnsUsageError()
    {
        using var repo = await TempRepo.CreateAsync();

        var (exit, _, error) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "missing.txt"), "--root", repo.Root);

        exit.Should().Be(64);
        error.Should().Contain("missing.txt");
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("src/C.cs:")]
    [InlineData("src/C.cs:x")]
    [InlineData(":3")]
    [InlineData("src/C.cs:-3")]
    public async Task Cli_MalformedAtEntry_ReturnsUsageError(string entry)
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        repo.Write("at.txt", "# a comment\n\n" + entry + "\n");
        var before = repo.ReadBytes("src/C.cs");

        var (exit, _, error) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(64);
        error.Should().Contain(entry);
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Cli_StripAtFile_RemovesListedComment()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        repo.Write("at.txt", "# reviewed list\n\nsrc/C.cs:3\n");

        var (exit, output, _) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(0);
        output.Should().Contain("removed\tsrc/C.cs\t3\tInline\t// trailing");
    }

    [Fact]
    public async Task Strip_InvalidUtf8File_ReturnsEnvironmentErrorAndWritesNothing()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/A.cs", WITH_INLINE_COMMENT);
        repo.WriteBytes("src/Bad.cs", [.. "class B { string s = \""u8, 0xE8, .. "\"; } // x\n"u8]);
        var beforeGood = repo.ReadBytes("src/A.cs");
        var beforeBad = repo.ReadBytes("src/Bad.cs");

        var (exit, _, error) = await RunAsync("strip", "--inline", "--root", repo.Root);

        exit.Should().Be(2);
        error.Should().Contain("src/Bad.cs");
        repo.ReadBytes("src/A.cs").Should().Equal(beforeGood);
        repo.ReadBytes("src/Bad.cs").Should().Equal(beforeBad);
    }

    [Fact]
    public async Task Cli_UpdateOnly_LimitsToPrefix()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a/A.cs", WITH_INLINE_COMMENT);
        repo.Write("b/B.cs", WITH_INLINE_COMMENT);
        (await RunAsync("update", "--init", "--root", repo.Root)).Exit.Should().Be(0);
        repo.Write("a/A.cs", "class C\n{\n    int _f = 1;\n}\n");
        repo.Write("b/B.cs", "class C\n{\n    int _f = 1;\n}\n");

        var (exit, _, _) = await RunAsync("update", "--only", "a/", "--root", repo.Root);

        exit.Should().Be(0);
        (await File.ReadAllTextAsync(Path.Combine(repo.Root, BASELINE_FILE), TestContext.Current.CancellationToken)).Should().Be("{\n  \"b/B.cs\": 1\n}\n");
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await Cli.RunAsync(args, output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }
}
