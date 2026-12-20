using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class SameCodeTests
{
    private const string BASE = "class C\n{\n    /// <summary>Doc.</summary>\n    void M()\n    {\n        // step\n        var s = \"a // b\";\n#if DEBUG\n        var d = 1;\n#endif\n    }\n}\n";

    [Fact]
    public async Task SameCode_OnlyCommentsRemoved_ReturnsIdentical()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("        // step\n", ""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task SameCode_DocCommentRemoved_ReturnsIdentical()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("    /// <summary>Doc.</summary>\n", ""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task SameCode_IdentifierChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("var s =", "var t ="));

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("src/C.cs:7").And.Contain("'s'").And.Contain("'t'");
    }

    [Fact]
    public async Task SameCode_StringLiteralContainingSlashesChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("\"a // b\"", "\"a \""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_PreprocessorDirectiveChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("#if DEBUG", "#if RELEASE"));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_DisabledTextChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("var d = 1;", "var d = 2;"));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_LineEndingsChanged_ReturnsIdentical()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("\n", "\r\n"));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task SameCode_UnknownBase_Throws()
    {
        using var repo = await RepoWithBaseAsync();

        var act = () => new Commands(repo.Root, new StringWriter(), new StringWriter()).SameCodeAsync("no-such-rev", [], TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<GitException>();
    }

    [Fact]
    public async Task SameCode_InterpolatedStringTextChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("var s = \"a // b\";", "var n = 1;\n        var s = $\"a {n} b\";"));
        await repo.CommitAllAsync();
        repo.Write("src/C.cs", ReadBase(repo).Replace("$\"a {n} b\"", "$\"a {n} c\""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_InterpolationHoleChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("var s = \"a // b\";", "var n = 1;\n        var m = 2;\n        var s = $\"a {n} b\";"));
        await repo.CommitAllAsync();
        repo.Write("src/C.cs", ReadBase(repo).Replace("{n}", "{m}"));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_CommentInsideDisabledTextChanged_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("var d = 1;", "var d = 1; // keep"));
        await repo.CommitAllAsync();
        repo.Write("src/C.cs", ReadBase(repo).Replace(" // keep", ""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task SameCode_TrailingCommentOnDirectiveRemoved_ReturnsIdentical()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("#if DEBUG", "#if DEBUG // note"));
        await repo.CommitAllAsync();
        repo.Write("src/C.cs", ReadBase(repo).Replace(" // note", ""));

        var (exit, _, _) = await RunAsync(repo);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task SameCode_UntrackedFileAdded_ReportsNotAllowed()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/N.cs", "class N { }\n");

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("added file not allowed: src/N.cs");
    }

    [Fact]
    public async Task SameCode_StagedFileAdded_ReportsNotAllowed()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/N.cs", "class N { }\n");
        await repo.GitAsync("add", "src/N.cs");

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("added file not allowed: src/N.cs");
    }

    [Fact]
    public async Task SameCode_AddedFileUnderAllowAdded_IsAllowedAndCounted()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("tools/Untracked.cs", "class U { }\n");
        repo.Write("tools/Staged.cs", "class S { }\n");
        await repo.GitAsync("add", "tools/Staged.cs");

        var (exit, output, _) = await RunAsync(repo, "tools/");

        exit.Should().Be(0);
        output.Should().Contain("M=0 identical, A=2 allowed, D=0, T=0, U=0, X=0.");
    }

    [Fact]
    public async Task SameCode_AddedFileOutsideAllowAdded_StillFails()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("tools/Allowed.cs", "class A { }\n");
        repo.Write("src/N.cs", "class N { }\n");

        var (exit, _, error) = await RunAsync(repo, "tools/");

        exit.Should().Be(1);
        error.Should().Contain("added file not allowed: src/N.cs").And.NotContain("tools/Allowed.cs");
    }

    [Fact]
    public async Task SameCode_DeletedFileUnderAllowAddedPath_StillFails()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("tools/T.cs", "class T { }\n");
        await repo.CommitAllAsync();
        File.Delete(Path.Combine(repo.Root, "tools/T.cs"));

        var (exit, _, error) = await RunAsync(repo, "tools/");

        exit.Should().Be(1);
        error.Should().Contain("deleted file: tools/T.cs");
    }

    [Fact]
    public async Task SameCode_FileRenamedWithoutEdit_ReportsDeleteAndAdd()
    {
        using var repo = await RepoWithBaseAsync();
        await repo.GitAsync("mv", "src/C.cs", "src/D.cs");

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("deleted file: src/C.cs").And.Contain("added file not allowed: src/D.cs");
    }

    [Fact]
    public async Task SameCode_AllIdentical_ReportsCountsPerStatus()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", BASE.Replace("        // step\n", ""));
        repo.Write("tools/N.cs", "class N { }\n");

        var (exit, output, _) = await RunAsync(repo, "tools/");

        exit.Should().Be(0);
        output.Should().MatchRegex(@"comment-lint: same code as HEAD \([0-9a-f]{8}\): M=1 identical, A=1 allowed, D=0, T=0, U=0, X=0\.");
    }

    [Fact]
    public async Task SameCode_GeneratedHeaderAdded_ReportsMismatch()
    {
        using var repo = await RepoWithBaseAsync();
        repo.Write("src/C.cs", "// <auto-generated />\n" + BASE);

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("generated status changed in src/C.cs: not generated -> generated");
    }

    [Fact]
    public async Task SameCode_GeneratedHeaderRemoved_ReportsMismatch()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "// <auto-generated />\n" + BASE);
        await repo.CommitAllAsync();
        repo.Write("src/C.cs", BASE);

        var (exit, _, error) = await RunAsync(repo);

        exit.Should().Be(1);
        error.Should().Contain("generated status changed in src/C.cs: generated -> not generated");
    }

    private static string ReadBase(TempRepo repo) => System.Text.Encoding.UTF8.GetString(repo.ReadBytes("src/C.cs"));

    private static async Task<TempRepo> RepoWithBaseAsync()
    {
        var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", BASE);
        await repo.CommitAllAsync();
        return repo;
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(TempRepo repo, params string[] allowAdded)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await new Commands(repo.Root, output, error).SameCodeAsync("HEAD", allowAdded, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }
}
