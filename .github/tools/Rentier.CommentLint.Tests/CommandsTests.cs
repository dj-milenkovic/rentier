using System.Text;
using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class CommandsTests
{
    private const string WITH_INLINE_COMMENT = "class C\n{\n    int _f = 1; // trailing\n}\n";

    [Fact]
    public async Task Update_BaselineMissingWithoutInit_Fails()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var error = new StringWriter();

        var exit = await new Commands(repo.Root, new StringWriter(), error).UpdateAsync(init: false, TestContext.Current.CancellationToken);

        exit.Should().Be(1);
        File.Exists(Path.Combine(repo.Root, ".github/comment-baseline.json")).Should().BeFalse();
        error.ToString().Should().Contain("--init");
    }

    [Fact]
    public async Task Update_BaselineMissingWithInit_WritesBaseline()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        var exit = await new Commands(repo.Root, new StringWriter(), new StringWriter()).UpdateAsync(init: true, TestContext.Current.CancellationToken);

        exit.Should().Be(0);
        var json = await File.ReadAllTextAsync(Path.Combine(repo.Root, ".github/comment-baseline.json"), TestContext.Current.CancellationToken);
        json.Should().Contain("\"src/C.cs\": 1");
    }

    [Fact]
    public async Task Update_CountWouldRise_IsRefused()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, TestContext.Current.CancellationToken);
        repo.Write("src/C.cs", "class C\n{\n    int _f = 1; // trailing\n    int _g = 2; // another\n}\n");

        var exit = await commands.UpdateAsync(init: false, TestContext.Current.CancellationToken);

        exit.Should().Be(1);
    }

    [Fact]
    public async Task Check_CountEqualsBaseline_Succeeds()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);
        var commands = new Commands(repo.Root, new StringWriter(), new StringWriter());
        await commands.UpdateAsync(init: true, TestContext.Current.CancellationToken);

        var exit = await commands.CheckAsync(TestContext.Current.CancellationToken);

        exit.Should().Be(0);
    }

    [Fact]
    public async Task Strip_FileWithBom_KeepsBom()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.WriteBytes("src/C.cs", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(WITH_INLINE_COMMENT)]);

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, atFile: null, TestContext.Current.CancellationToken);

        var bytes = repo.ReadBytes("src/C.cs");
        bytes.Should().StartWith(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes).Should().Be("﻿class C\n{\n    int _f = 1;\n}\n");
    }

    [Fact]
    public async Task Strip_FileWithoutBom_DoesNotAddOne()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", WITH_INLINE_COMMENT);

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, atFile: null, TestContext.Current.CancellationToken);

        repo.ReadBytes("src/C.cs").Take(3).Should().NotEqual(Encoding.UTF8.GetPreamble());
    }

    [Fact]
    public async Task Strip_CrlfFile_KeepsCrlf()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("src/C.cs", "class C\r\n{\r\n    void M()\r\n    {\r\n        // step\r\n        var x = 1;\r\n    }\r\n}\r\n");

        await new Commands(repo.Root, new StringWriter(), new StringWriter()).StripAsync(allInline: true, atFile: null, TestContext.Current.CancellationToken);

        Encoding.UTF8.GetString(repo.ReadBytes("src/C.cs")).Should().Be("class C\r\n{\r\n    void M()\r\n    {\r\n        var x = 1;\r\n    }\r\n}\r\n");
    }
}
