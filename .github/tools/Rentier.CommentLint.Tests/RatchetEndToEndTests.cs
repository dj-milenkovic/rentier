using System.Text;
using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class RatchetEndToEndTests
{
    private const string BASELINE_FILE = ".github/comment-baseline.json";
    private const string CODE = "class C\n{\n    int Value() => 3;\n}\n";
    private const string WITH_INLINE_COMMENT = "class C\n{\n    int _f = 1; // trailing\n}\n";
    private const string WITH_TWO_INLINE_COMMENTS = "class C\n{\n    int _f = 1; // trailing\n    int _g = 2; // second\n}\n";

    [Fact]
    public async Task SameCode_FileDeleted_ReportsMismatch()
    {
        using var repo = await RepoAsync(("src/A.cs", CODE), ("src/B.cs", "class B { }\n"));
        File.Delete(Path.Combine(repo.Root, "src/B.cs"));

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("deleted file: src/B.cs").And.Contain("D=1");
        output.Should().NotContain("same code as");
    }

    [Fact]
    public async Task SameCode_FileRenamedAndEdited_ReportsMismatch()
    {
        using var repo = await RepoAsync(("src/R.cs", CODE));
        await repo.GitAsync("mv", "src/R.cs", "src/R2.cs");
        repo.Write("src/R2.cs", CODE.Replace("=> 3", "=> 4"));

        var (exit, _, error) = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("deleted file: src/R.cs").And.Contain("added file not allowed: src/R2.cs");
    }

    [Fact]
    public async Task SameCode_FileRenamedAndEdited_StillFailsWhenTheNewPathIsAllowed()
    {
        using var repo = await RepoAsync(("src/R.cs", CODE));
        await repo.GitAsync("mv", "src/R.cs", "src/R2.cs");
        repo.Write("src/R2.cs", CODE.Replace("=> 3", "=> 4"));

        var (exit, _, error) = await RunAsync("same-code", "--base", "HEAD", "--allow-added", "src/", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("deleted file: src/R.cs").And.NotContain("added file not allowed");
    }

    [Fact]
    public async Task SameCode_FileAdded_ReportsUnlessAllowed()
    {
        using var repo = await RepoAsync(("src/A.cs", CODE));
        repo.Write("tools/N.cs", "class N { }\n");

        var refused = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);
        var wrongDirectory = await RunAsync("same-code", "--base", "HEAD", "--allow-added", "src/", "--root", repo.Root);
        var allowed = await RunAsync("same-code", "--base", "HEAD", "--allow-added", "tools/", "--root", repo.Root);

        refused.Exit.Should().Be(1);
        refused.Error.Should().Contain("added file not allowed: tools/N.cs");
        wrongDirectory.Exit.Should().Be(1);
        wrongDirectory.Error.Should().Contain("added file not allowed: tools/N.cs");
        allowed.Exit.Should().Be(0);
        allowed.Output.Should().Contain("M=0 identical, A=1 allowed, D=0, T=0, U=0, X=0.");
    }

    [Fact]
    public async Task SameCode_DeleteAddAndRenameTogether_ListsEveryFindingAndFails()
    {
        using var repo = await RepoAsync(("src/B.cs", "class B { }\n"), ("src/R.cs", CODE));
        File.Delete(Path.Combine(repo.Root, "src/B.cs"));
        repo.Write("src/N.cs", "class N { }\n");
        await repo.GitAsync("mv", "src/R.cs", "src/R2.cs");
        repo.Write("src/R2.cs", CODE.Replace("=> 3", "=> 4"));

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        exit.Should().Be(1);
        output.Should().NotContain("same code as");
        error.Should().Contain("deleted file: src/B.cs")
            .And.Contain("added file not allowed: src/N.cs")
            .And.Contain("deleted file: src/R.cs")
            .And.Contain("added file not allowed: src/R2.cs")
            .And.Contain("D=2");
    }

    [Fact]
    public async Task SameCode_InvalidUtf8ByteChanged_ReturnsEnvironmentError()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.WriteBytes("src/A.cs", Latin1Literal(0xE8));
        await repo.CommitAllAsync();
        repo.WriteBytes("src/A.cs", Latin1Literal(0xEF, 0xBF, 0xBD));

        var (exit, output, error) = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        exit.Should().Be(2);
        output.Should().NotContain("same code as");
        error.Should().Contain("src/A.cs").And.Contain("UTF-8");
    }

    [Fact]
    public async Task SameCode_InvalidUtf8InWorkingTreeOnly_ReturnsEnvironmentError()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.WriteBytes("src/A.cs", Latin1Literal(0xEF, 0xBF, 0xBD));
        await repo.CommitAllAsync();
        repo.WriteBytes("src/A.cs", Latin1Literal(0xE8));

        var (exit, _, error) = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        exit.Should().Be(2);
        error.Should().Contain("src/A.cs").And.Contain("UTF-8");
    }

    [Fact]
    public async Task Update_InitWithExistingBaseline_IsRefused()
    {
        using var repo = await RepoWithBaselineAsync(("src/A.cs", WITH_INLINE_COMMENT), ("src/C.cs", CODE));
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var before = repo.ReadBytes(BASELINE_FILE);

        var update = await RunAsync("update", "--root", repo.Root);
        var init = await RunAsync("update", "--init", "--root", repo.Root);
        var check = await RunAsync("check", "--root", repo.Root);

        update.Exit.Should().Be(1);
        init.Exit.Should().Be(1);
        init.Error.Should().Contain("already exists");
        repo.ReadBytes(BASELINE_FILE).Should().Equal(before);
        check.Exit.Should().Be(1);
        check.Error.Should().Contain("src/C.cs:3");
    }

    [Fact]
    public async Task Ratchet_GeneratedHeaderPlusNewComments_CannotLeaveBaseline()
    {
        using var repo = await RepoWithBaselineAsync(("src/A.cs", WITH_INLINE_COMMENT));
        await repo.CommitAllAsync();
        repo.Write("src/A.cs", "// <auto-generated />\n" + WITH_TWO_INLINE_COMMENTS);
        var before = repo.ReadBytes(BASELINE_FILE);

        var check = await RunAsync("check", "--root", repo.Root);
        var update = await RunAsync("update", "--root", repo.Root);
        var checkAfterUpdate = await RunAsync("check", "--root", repo.Root);
        var sameCode = await RunAsync("same-code", "--base", "HEAD", "--root", repo.Root);

        check.Exit.Should().Be(1);
        check.Error.Should().Contain("left the ratchet scope: src/A.cs (generated)");
        update.Exit.Should().Be(1);
        update.Error.Should().Contain("left the ratchet scope: src/A.cs (generated)");
        repo.ReadBytes(BASELINE_FILE).Should().Equal(before);
        checkAfterUpdate.Exit.Should().Be(1);
        sameCode.Exit.Should().Be(1);
        sameCode.Error.Should().Contain("generated status changed in src/A.cs: not generated -> generated");
    }

    [Fact]
    public async Task Strip_At_UnmatchedEntry_ExitsOne()
    {
        using var repo = await RepoAsync(("src/X.cs", "class X\n{\n    int _a = 1;\n    int _b = 2; // second\n    int _c = 3; // third\n}\n"));
        repo.Write("at.txt", "src/X.cs:4\nsrc/X.cs:2\nsrc/X.cs:15\n.\\src\\X.cs:5\n");
        var before = repo.ReadBytes("src/X.cs");

        var (exit, output, error) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("unmatched src/X.cs:2 (no comment on line)")
            .And.Contain("unmatched src/X.cs:15 (no comment on line)")
            .And.Contain("unmatched .\\src\\X.cs:5 (path not as listed)")
            .And.Contain("nothing written");
        output.Should().NotContain("removed");
        repo.ReadBytes("src/X.cs").Should().Equal(before);
    }

    private const string MULTI_LINE_BLOCK_SHARING_LINES = "class Z\n{\n    int x = 1; /* s\n e */ int y = 2;\n}\n";

    [Fact]
    public async Task Strip_At_SelfCheckFailsInLaterFile_WritesNoFile()
    {
        using var repo = await RepoAsync(("src/A.cs", WITH_INLINE_COMMENT), ("src/Z.cs", MULTI_LINE_BLOCK_SHARING_LINES));
        repo.Write("at.txt", "src/A.cs:3\nsrc/Z.cs:3\n");
        var beforeA = repo.ReadBytes("src/A.cs");
        var beforeZ = repo.ReadBytes("src/Z.cs");

        var (exit, _, error) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("self-check failed for src/Z.cs").And.Contain("Nothing written.");
        repo.ReadBytes("src/A.cs").Should().Equal(beforeA);
        repo.ReadBytes("src/Z.cs").Should().Equal(beforeZ);
    }

    [Fact]
    public async Task StripInline_SelfCheckFailsInLaterFile_WritesNoFile()
    {
        using var repo = await RepoAsync(("src/A.cs", WITH_INLINE_COMMENT), ("src/Z.cs", MULTI_LINE_BLOCK_SHARING_LINES));
        var beforeA = repo.ReadBytes("src/A.cs");
        var beforeZ = repo.ReadBytes("src/Z.cs");

        var (exit, _, error) = await RunAsync("strip", "--inline", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("self-check failed for src/Z.cs").And.Contain("Nothing written.");
        repo.ReadBytes("src/A.cs").Should().Equal(beforeA);
        repo.ReadBytes("src/Z.cs").Should().Equal(beforeZ);
    }

    [Fact]
    public async Task Strip_At_DeclarationCommentAboveField_KeepsTrailingCommentOnNextLine()
    {
        using var repo = await RepoAsync(("src/D.cs", "class D\n{\n    // a\n    int _x; // b\n}\n"));
        repo.Write("at.txt", "src/D.cs:3\n");

        var (exit, output, _) = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);

        exit.Should().Be(0);
        output.Replace("\r\n", "\n").Should().Contain("removed\tsrc/D.cs\t3\tDeclaration\t// a\n").And.NotContain("// b\n");
        Encoding.UTF8.GetString(repo.ReadBytes("src/D.cs")).Should().Be("class D\n{\n    int _x; // b\n}\n");
    }

    [Fact]
    public async Task Cli_OutsideGitRepository_ReturnsEnvironmentError()
    {
        var directory = Path.Combine(Path.GetTempPath(), "comment-lint-nogit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "A.cs"), CODE, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(directory, "at.txt"), "A.cs:1\n", TestContext.Current.CancellationToken);

            foreach (var args in new[]
            {
                new[] { "check" },
                new[] { "list" },
                new[] { "update" },
                new[] { "update", "--init" },
                new[] { "strip", "--inline" },
                new[] { "strip", "--at", Path.Combine(directory, "at.txt") },
                new[] { "same-code", "--base", "HEAD" },
            })
            {
                var (exit, _, error) = await RunAsync([.. args, "--root", directory]);

                exit.Should().Be(2, because: string.Join(' ', args));
                error.Should().Contain("not inside a git work tree", because: string.Join(' ', args));
            }

            File.Exists(Path.Combine(directory, ".github", "comment-baseline.json")).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Check_CountGrew_Fails()
    {
        using var repo = await RepoWithBaselineAsync(("src/C.cs", WITH_INLINE_COMMENT));
        repo.Write("src/C.cs", WITH_TWO_INLINE_COMMENTS);

        var (exit, output, error) = await RunAsync("check", "--root", repo.Root);

        exit.Should().Be(1);
        output.Should().NotContain("OK");
        error.Should().Contain("src/C.cs: 2 inline comments (baseline allows 1)")
            .And.Contain("src/C.cs:3")
            .And.Contain("src/C.cs:4");
    }

    [Fact]
    public async Task Check_NewFileWithInlineComment_Fails()
    {
        using var repo = await RepoWithBaselineAsync(("src/C.cs", WITH_INLINE_COMMENT));
        repo.Write("src/New.cs", WITH_INLINE_COMMENT);

        var (exit, _, error) = await RunAsync("check", "--root", repo.Root);

        exit.Should().Be(1);
        error.Should().Contain("src/New.cs: 1 inline comments (baseline allows 0)").And.Contain("src/New.cs:3");
    }

    [Fact]
    public async Task Check_CountShrankWithoutUpdate_Fails()
    {
        using var repo = await RepoWithBaselineAsync(("src/C.cs", WITH_TWO_INLINE_COMMENTS));
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        var (exit, output, error) = await RunAsync("check", "--root", repo.Root);

        exit.Should().Be(1);
        output.Should().NotContain("OK");
        error.Should().Contain("update").And.Contain("src/C.cs: 2 -> 1");
    }

    [Fact]
    public async Task Ratchet_StripThenCheckThenUpdate_LocksTheRemovalIn()
    {
        using var repo = await RepoWithBaselineAsync(("src/C.cs", WITH_TWO_INLINE_COMMENTS));

        repo.Write("at.txt", "src/C.cs:3\n");

        var strip = await RunAsync("strip", "--at", Path.Combine(repo.Root, "at.txt"), "--root", repo.Root);
        var shrunk = await RunAsync("check", "--root", repo.Root);
        var update = await RunAsync("update", "--root", repo.Root);
        var locked = await RunAsync("check", "--root", repo.Root);

        strip.Exit.Should().Be(0);
        shrunk.Exit.Should().Be(1);
        update.Exit.Should().Be(0);
        locked.Exit.Should().Be(0);
        locked.Output.Should().Contain("OK (1 inline comments remain in the baseline, 1 files)");
    }

    private static byte[] Latin1Literal(params byte[] literal) => [.. "class A { string s = \""u8, .. literal, .. "\"; }\n"u8];

    private static async Task<TempRepo> RepoAsync(params (string Path, string Text)[] files)
    {
        var repo = await TempRepo.CreateAsync();
        foreach (var (path, text) in files)
        {
            repo.Write(path, text);
        }

        await repo.CommitAllAsync();
        return repo;
    }

    private static async Task<TempRepo> RepoWithBaselineAsync(params (string Path, string Text)[] files)
    {
        var repo = await TempRepo.CreateAsync();
        foreach (var (path, text) in files)
        {
            repo.Write(path, text);
        }

        (await RunAsync("update", "--init", "--root", repo.Root)).Exit.Should().Be(0);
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
