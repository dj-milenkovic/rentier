using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class CommentStripperTests
{
    private static readonly HashSet<int> NoLines = [];

    [Fact]
    public void Strip_InlineLineComment_RemovesWholeLine()
    {
        const string source = "class C\n{\n    void M()\n    {\n        // Step 1\n        var x = 1;\n    }\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text
            .Should().Be("class C\n{\n    void M()\n    {\n        var x = 1;\n    }\n}\n");
    }

    [Fact]
    public void Strip_TrailingComment_KeepsCode()
    {
        const string source = "class C\n{\n    int _f = 1; // trailing\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text
            .Should().Be("class C\n{\n    int _f = 1;\n}\n");
    }

    [Fact]
    public void Strip_InlineBlockCommentBetweenTokens_KeepsBothSides()
    {
        const string source = "class C\n{\n    int M() => /* why */ 1;\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text
            .Should().Be("class C\n{\n    int M() => 1;\n}\n");
    }

    [Fact]
    public void Strip_AllInline_LeavesDeclarationComments()
    {
        const string source = "/// <summary>Doc.</summary>\nclass C\n{\n    // field contract\n    int _f; // trailing\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text
            .Should().Be("/// <summary>Doc.</summary>\nclass C\n{\n    // field contract\n    int _f;\n}\n");
    }

    [Fact]
    public void Strip_At_DocCommentEntry_RemovesWholeDocComment()
    {
        const string source = "class C\n{\n    /// <summary>\n    /// Gets the name.\n    /// </summary>\n    string Name { get; }\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 3 }).Text
            .Should().Be("class C\n{\n    string Name { get; }\n}\n");
    }

    [Fact]
    public void Strip_At_FirstLineOfDeclarationBlock_RemovesOnlyThatLine()
    {
        const string source = "class C\n{\n    // ── Section ──\n    // more of the block\n    int _f;\n\n    // another block\n    int _g;\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 3 }).Text
            .Should().Be("class C\n{\n    // more of the block\n    int _f;\n\n    // another block\n    int _g;\n}\n");
    }

    [Fact]
    public void Strip_At_EveryLineOfBlockListed_RemovesTheWholeBlock()
    {
        const string source = "class C\n{\n    // ── Section ──\n    // more of the block\n    int _f;\n\n    // another block\n    int _g;\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 3, 4 }).Text
            .Should().Be("class C\n{\n    int _f;\n\n    // another block\n    int _g;\n}\n");
    }

    [Fact]
    public void Strip_SectionDividerBetweenMembers_DoesNotLeaveDoubleBlankLines()
    {
        const string source = "class C\n{\n    int _f;\n\n    // ── Section ──\n\n    int _g;\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 5 }).Text
            .Should().Be("class C\n{\n    int _f;\n\n    int _g;\n}\n");
    }

    [Fact]
    public void Strip_CommentMarkersInsideRawString_AreUntouched()
    {
        const string source = "class C\n{\n    string S = \"\"\"\n        // keep\n        \"\"\";\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text.Should().Be(source);
    }

    [Fact]
    public void Strip_CrLfLineEndings_ArePreserved()
    {
        const string source = "class C\r\n{\r\n    int _f = 1; // trailing\r\n    // own line\r\n    int _g;\r\n}\r\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Text
            .Should().Be("class C\r\n{\r\n    int _f = 1;\r\n    // own line\r\n    int _g;\r\n}\r\n");
    }

    [Theory]
    [InlineData("#pragma warning disable CS0168 // new excuse\nclass C { }\n", "#pragma warning disable CS0168\nclass C { }\n")]
    [InlineData("class C\n{\n#if DEBUG // debug only\n    int _f;\n#endif\n}\n", "class C\n{\n#if DEBUG\n    int _f;\n#endif\n}\n")]
    public void Strip_Inline_TrailingCommentAfterDirective_KeepsDirective(string source, string expected)
    {
        CommentStripper.Strip(source, allInline: true, NoLines).Text.Should().Be(expected);
    }

    [Fact]
    public void Strip_Removed_ListsLinePlacementAndTextOfEveryRemovedComment()
    {
        const string source = "class C\n{\n    // keep\n    int _f; // trailing\n    void M()\n    {\n        // step\n    }\n}\n";

        var result = CommentStripper.Strip(source, allInline: true, NoLines);

        result.Removed.Should().Equal(
            new RemovedComment(4, CommentPlacement.Inline, "// trailing"),
            new RemovedComment(7, CommentPlacement.Inline, "// step"));
    }
}
