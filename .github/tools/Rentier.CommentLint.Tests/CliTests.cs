using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class CliTests
{
    private const string WITH_INLINE_COMMENT = "class C\n{\n    int _f = 1; // trailing\n}\n";
    private const string BASELINE_FILE = ".github/comment-baseline.json";
    private const string ABSOLUTE_SRC = "<absolute path of src>";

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

    [Theory]
    [InlineData(":/")]
    [InlineData(":(exclude)src/")]
    [InlineData(":!src/")]
    [InlineData("*.cs")]
    [InlineData("src/*")]
    [InlineData("src/[ab]/")]
    public async Task SameCode_AllowAddedPathspecMagicOrWildcard_ReturnsUsageError(string value)
    {
        using var repo = await RepoWithAddedFileAsync();

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", value, "--root", repo.Root);

        exit.Should().Be(64);
        error.Should().Contain($"--allow-added needs a repository-relative directory: '{value}'").And.Contain("Usage:");
        output.Should().NotContain("same code");
    }

    [Theory]
    [InlineData("src/C.cs")]
    [InlineData("missing/")]
    [InlineData(".")]
    [InlineData("./src/")]
    [InlineData(ABSOLUTE_SRC)]
    [InlineData("src\\sub")]
    [InlineData("../x/")]
    [InlineData("src/../src/")]
    [InlineData("/src")]
    [InlineData("C:src")]
    [InlineData(" ")]
    [InlineData("src.")]
    [InlineData("src ")]
    [InlineData("src::$INDEX_ALLOCATION")]
    public async Task SameCode_AllowAddedNotARepositoryDirectory_ReturnsUsageError(string value)
    {
        using var repo = await RepoWithAddedFileAsync();
        var allowAdded = value == ABSOLUTE_SRC ? repo.Root.Replace('\\', '/') + "/src" : value;

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", allowAdded, "--root", repo.Root);

        exit.Should().Be(64);
        error.Should().Contain($"--allow-added needs a repository-relative directory: '{allowAdded}'").And.Contain("Usage:");
        output.Should().NotContain("same code");
    }

    [Theory]
    [InlineData("src//sub")]
    [InlineData("src/./sub")]
    [InlineData("SRC/sub")]
    public async Task SameCode_AllowAddedExistingDirectoryNotSpelledAsGitPrintsIt_ReturnsUsageError(string value)
    {
        using var repo = await RepoWithAddedFileAsync();
        File.Delete(Path.Combine(repo.Root, "src/N.cs"));
        repo.Write("src/sub/N.cs", "class N { }\n");

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", value, "--root", repo.Root);

        exit.Should().Be(64);
        error.Should().Contain($"--allow-added needs a repository-relative directory: '{value}'").And.Contain("Usage:");
        output.Should().NotContain("same code");
    }

    [Theory]
    [InlineData("tools")]
    [InlineData("tools/")]
    public async Task SameCode_AllowAddedDirectoryWithOrWithoutTrailingSlash_AllowsFilesUnderIt(string value)
    {
        using var repo = await RepoWithAddedFileAsync();
        repo.Write("tools/N.cs", "class N { }\n");
        repo.Write("tools/sub/S.cs", "class S { }\n");
        await repo.GitAsync("add", "tools/sub/S.cs");
        File.Delete(Path.Combine(repo.Root, "src/N.cs"));

        var (exit, output, _) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", value, "--root", repo.Root);

        exit.Should().Be(0);
        output.Should().Contain("M=0 identical, A=2 allowed, D=0, T=0, U=0, X=0.");
    }

    [Fact]
    public async Task SameCode_AllowAddedDotDirectory_AllowsFilesUnderIt()
    {
        using var repo = await RepoWithAddedFileAsync();
        File.Delete(Path.Combine(repo.Root, "src/N.cs"));
        repo.Write(".github/tools/N.cs", "class N { }\n");

        var (exit, output, _) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", ".github/tools", "--root", repo.Root);

        exit.Should().Be(0);
        output.Should().Contain("M=0 identical, A=1 allowed, D=0, T=0, U=0, X=0.");
    }

    [Fact]
    public async Task SameCode_AllowAddedDirectory_DoesNotAllowSiblingWithSamePrefix()
    {
        using var repo = await RepoWithAddedFileAsync();
        File.Delete(Path.Combine(repo.Root, "src/N.cs"));
        repo.Write("src/A/x.cs", "class X { }\n");
        repo.Write("src/AB/x.cs", "class Y { }\n");

        var (exit, _, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", "src/A", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("added file not allowed: src/AB/x.cs").And.NotContain("src/A/x.cs").And.Contain("A=1 allowed");
    }

    [Fact]
    public async Task SameCode_AllowAddedNestedDirectory_AllowsOnlyThatSubtree()
    {
        using var repo = await RepoWithAddedFileAsync();
        File.Delete(Path.Combine(repo.Root, "src/N.cs"));
        repo.Write("src/sub/N1.cs", "class N1 { }\n");
        repo.Write("src/sub/deep/N2.cs", "class N2 { }\n");
        repo.Write("src/Other.cs", "class Other { }\n");

        var (exit, _, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", "src/sub", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("added file not allowed: src/Other.cs").And.NotContain("src/sub/").And.Contain("A=2 allowed");
    }

    private static async Task<TempRepo> RepoWithAddedFileAsync()
    {
        var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C { }\n");
        repo.Write("src/sub/D.cs", "class D { }\n");
        await repo.CommitAllAsync();
        repo.Write("src/N.cs", "class N { }\n");
        return repo;
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await Cli.RunAsync(args, output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }
}
