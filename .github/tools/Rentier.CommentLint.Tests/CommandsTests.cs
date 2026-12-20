using System.Text;
using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class CommandsTests
{
    private const string WITH_INLINE_COMMENT = "class C\n{\n    int _f = 1; // trailing\n}\n";
    private const string BASELINE_FILE = ".github/comment-baseline.json";

    private static readonly IReadOnlyList<string> NoPrefixes = [];

    [Fact]
    public async Task Update_BaselineMissingWithoutInit_Fails()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).UpdateAsync(init: false, NoPrefixes, TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        File.Exists(Path.Combine(repo.Root, BASELINE_FILE)).Should().BeFalse();
        error.ToString().Should().Contain("update --init");
    }

    [Fact]
    public async Task Update_BaselineMissingWithInit_WritesBaseline()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        var exit = await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        var json = await File.ReadAllTextAsync(Path.Combine(repo.Root, BASELINE_FILE), TestContext.Current.CancellationToken);
        json.Should().Contain("\"src/C.cs\": 1");
    }

    [Fact]
    public async Task Update_InitWithWhitespaceOnlyBaseline_WritesBaseline()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        repo.Write(BASELINE_FILE, "  \n\n");

        var exit = await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        (await File.ReadAllTextAsync(Path.Combine(repo.Root, BASELINE_FILE), TestContext.Current.CancellationToken)).Should().Contain("\"src/C.cs\": 1");
    }

    [Fact]
    public async Task Update_CountWouldRise_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        repo.Write("src/C.cs", "class C\n{\n    int _f = 1; // trailing\n    int _g = 2; // another\n}\n");

        var exit = await commands.UpdateAsync(init: false, NoPrefixes, TestContext.Current.CancellationToken);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task Update_Only_ChangesOnlyKeysUnderPrefix()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a/A.cs", "class A\n{\n    int _f = 1; // one\n    int _g = 1; // two\n}\n");
        repo.Write("b/B.cs", "class B\n{\n    int _f = 1; // one\n    int _g = 1; // two\n}\n");
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        repo.Write("a/A.cs", "class A\n{\n    int _f = 1; // one\n    int _g = 1;\n}\n");
        repo.Write("b/B.cs", "class B\n{\n    int _f = 1; // one\n    int _g = 1;\n}\n");

        var exit = await commands.UpdateAsync(init: false, ["a/"], TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        var json = await File.ReadAllTextAsync(Path.Combine(repo.Root, BASELINE_FILE), TestContext.Current.CancellationToken);
        json.Should().Be("{\n  \"a/A.cs\": 1,\n  \"b/B.cs\": 2\n}\n");
    }

    [Fact]
    public async Task Update_Only_RaiseUnderPrefix_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a/A.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        var before = repo.ReadBytes(BASELINE_FILE);
        repo.Write("a/A.cs", "class C\n{\n    int _f = 1; // trailing\n    int _g = 2; // another\n}\n");

        var exit = await commands.UpdateAsync(init: false, ["a/"], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        repo.ReadBytes(BASELINE_FILE).Should().Equal(before);
    }

    [Fact]
    public async Task Update_Only_NewFileUnderPrefixWithInlineComments_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a/A.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        var before = repo.ReadBytes(BASELINE_FILE);
        repo.Write("a/New.cs", WITH_INLINE_COMMENT);

        var exit = await commands.UpdateAsync(init: false, ["a/"], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        repo.ReadBytes(BASELINE_FILE).Should().Equal(before);
    }

    [Fact]
    public async Task Update_Only_RaiseOutsidePrefix_DoesNotBlockThePrefix()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a/A.cs", WITH_INLINE_COMMENT);
        repo.Write("b/B.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        repo.Write("a/A.cs", "class C\n{\n    int _f = 1;\n}\n");
        repo.Write("b/B.cs", "class C\n{\n    int _f = 1; // trailing\n    int _g = 2; // another\n}\n");

        var exit = await commands.UpdateAsync(init: false, ["a/"], TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        var json = await File.ReadAllTextAsync(Path.Combine(repo.Root, BASELINE_FILE), TestContext.Current.CancellationToken);
        json.Should().Be("{\n  \"b/B.cs\": 1\n}\n");
    }

    [Fact]
    public async Task Check_CountEqualsBaseline_Succeeds()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);

        var exit = await commands.CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task Check_BaselineMissing_FailsNamingUpdateInit()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("update --init");
    }

    [Fact]
    public async Task Check_BaselinedFileBecameGenerated_Fails()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        repo.Write("src/C.cs", "// <auto-generated />\n" + WITH_INLINE_COMMENT);
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("left the ratchet scope: src/C.cs (generated)");
    }

    [Fact]
    public async Task Update_BaselinedFileBecameGenerated_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        var before = repo.ReadBytes(BASELINE_FILE);
        repo.Write("src/C.cs", "// <auto-generated />\n" + WITH_INLINE_COMMENT);
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).UpdateAsync(init: false, NoPrefixes, TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("left the ratchet scope: src/C.cs (generated)");
        repo.ReadBytes(BASELINE_FILE).Should().Equal(before);
    }

    [Fact]
    public async Task Check_BaselinedFileIgnoredButOnDisk_Fails()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        repo.Write(".gitignore", "src/C.cs\n");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("left the ratchet scope: src/C.cs (ignored)");
    }

    [Fact]
    public async Task Check_BaselinedFileUnderEvalsOnDisk_Fails()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("evals/Fixture.cs", WITH_INLINE_COMMENT);
        repo.Write(BASELINE_FILE, "{\n  \"evals/Fixture.cs\": 1\n}\n");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("left the ratchet scope: evals/Fixture.cs (evals)");
    }

    [Fact]
    public async Task Check_BaselinedFileDeleted_ReportsShrink()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, NoPrefixes, TestContext.Current.CancellationToken);
        File.Delete(Path.Combine(repo.Root, "src/C.cs"));
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("src/C.cs: 1 -> 0").And.Contain("update");
    }

    [Fact]
    public async Task Strip_FileWithBom_KeepsBom()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.WriteBytes("src/C.cs", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(WITH_INLINE_COMMENT)]);

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, at: [], TestContext.Current.CancellationToken);

        var bytes = repo.ReadBytes("src/C.cs");
        bytes.Should().StartWith(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes).Should().Be("﻿class C\n{\n    int _f = 1;\n}\n");
    }

    [Fact]
    public async Task Strip_FileWithoutBom_DoesNotAddOne()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, at: [], TestContext.Current.CancellationToken);

        repo.ReadBytes("src/C.cs").Take(3).Should().NotEqual(Encoding.UTF8.GetPreamble());
    }

    [Fact]
    public async Task Strip_CrlfFile_KeepsCrlf()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C\r\n{\r\n    void M()\r\n    {\r\n        // step\r\n        var x = 1;\r\n    }\r\n}\r\n");

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, at: [], TestContext.Current.CancellationToken);

        Encoding.UTF8.GetString(repo.ReadBytes("src/C.cs")).Should().Be("class C\r\n{\r\n    void M()\r\n    {\r\n        var x = 1;\r\n    }\r\n}\r\n");
    }

    [Fact]
    public async Task Strip_Inline_PrintsEveryRemovedComment()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C\n{\n    // keep\n    int _f = 1; // trailing\n    void M()\n    {\n        // step\n    }\n}\n");
        var output = new StringWriter();

        var exit = await new Commands(repo.Root, output, new StringWriter()).StripAsync(allInline: true, at: [], TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        output.ToString().Replace("\r\n", "\n").Should().Be(
            "removed\tsrc/C.cs\t4\tInline\t// trailing\n" +
            "removed\tsrc/C.cs\t7\tInline\t// step\n" +
            "comment-lint: removed 2 comments in 1 files; 0 unmatched.\n");
    }

    [Fact]
    public async Task Strip_At_PrintsEveryRemovedCommentInListFormat()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C\n{\n    // keep\n    int _f = 1; // trailing\n    void M()\n    {\n        // step\n        /* a\n           b */\n    }\n}\n");
        var output = new StringWriter();

        var exit = await new Commands(repo.Root, output, new StringWriter()).StripAsync(
            allInline: false,
            [new AtEntry("src/C.cs", 8), new AtEntry("src/C.cs", 4)],
            TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        output.ToString().Replace("\r\n", "\n").Should().Be(
            "removed\tsrc/C.cs\t4\tInline\t// trailing\n" +
            "removed\tsrc/C.cs\t8\tInline\t/* a\\n           b */\n" +
            "comment-lint: removed 2 comments in 1 files; 0 unmatched.\n");
        Encoding.UTF8.GetString(repo.ReadBytes("src/C.cs")).Should().Be("class C\n{\n    // keep\n    int _f = 1;\n    void M()\n    {\n        // step\n    }\n}\n");
    }

    [Fact]
    public async Task Strip_At_EntryWithoutComment_ReportsUnmatchedAndWritesNothing()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var before = repo.ReadBytes("src/C.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(
            allInline: false,
            [new AtEntry("src/C.cs", 3), new AtEntry("src/C.cs", 2)],
            TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("unmatched src/C.cs:2 (no comment on line)");
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Theory]
    [InlineData(".\\src\\C.cs")]
    [InlineData("./src/C.cs")]
    [InlineData("src\\C.cs")]
    public async Task Strip_At_PathNotAsListed_IsUnmatched(string entryPath)
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var before = repo.ReadBytes("src/C.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(allInline: false, [new AtEntry(entryPath, 3)], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain($"unmatched {entryPath}:3 (path not as listed)");
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Strip_At_AbsolutePath_IsUnmatchedAsNotListed()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var absolute = Path.Combine(repo.Root, "src", "C.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(allInline: false, [new AtEntry(absolute, 3)], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("(path not as listed)");
    }

    [Fact]
    public async Task Strip_At_LineWithTwoComments_IsRefusedAsAmbiguous()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C\n{\n    int _f = /* a */ 1; // b\n}\n");
        var before = repo.ReadBytes("src/C.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(allInline: false, [new AtEntry("src/C.cs", 3)], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("ambiguous src/C.cs:3 (2 comments)");
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Strip_At_DuplicateEntry_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var before = repo.ReadBytes("src/C.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(
            allInline: false,
            [new AtEntry("src/C.cs", 3), new AtEntry("src/C.cs", 3)],
            TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("duplicate src/C.cs:3");
        repo.ReadBytes("src/C.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Strip_At_GeneratedFile_IsUnmatched()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/Gen.cs", "// <auto-generated />\nclass Gen\n{\n    int _f = 1; // trailing\n}\n");
        var before = repo.ReadBytes("src/Gen.cs");
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).StripAsync(allInline: false, [new AtEntry("src/Gen.cs", 4)], TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        error.ToString().Should().Contain("unmatched src/Gen.cs:4 (path not in scope)");
        repo.ReadBytes("src/Gen.cs").Should().Equal(before);
    }

    [Fact]
    public async Task Strip_At_OneUnmatchedEntryAmongFiles_WritesNoFileAtAll()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/A.cs", WITH_INLINE_COMMENT);
        repo.Write("src/B.cs", WITH_INLINE_COMMENT);
        var beforeA = repo.ReadBytes("src/A.cs");

        var exit = await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(
            allInline: false,
            [new AtEntry("src/A.cs", 3), new AtEntry("src/B.cs", 1)],
            TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        repo.ReadBytes("src/A.cs").Should().Equal(beforeA);
    }
}
