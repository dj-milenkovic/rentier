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

        CommentStripper.Strip(source, allInline: true, NoLines)
            .Should().Be("class C\n{\n    void M()\n    {\n        var x = 1;\n    }\n}\n");
    }

    [Fact]
    public void Strip_TrailingComment_KeepsCode()
    {
        const string source = "class C\n{\n    int _f = 1; // trailing\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines)
            .Should().Be("class C\n{\n    int _f = 1;\n}\n");
    }

    [Fact]
    public void Strip_InlineBlockCommentBetweenTokens_KeepsBothSides()
    {
        const string source = "class C\n{\n    int M() => /* why */ 1;\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines)
            .Should().Be("class C\n{\n    int M() => 1;\n}\n");
    }

    [Fact]
    public void Strip_AllInline_LeavesDeclarationComments()
    {
        const string source = "/// <summary>Doc.</summary>\nclass C\n{\n    // field contract\n    int _f; // trailing\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines)
            .Should().Be("/// <summary>Doc.</summary>\nclass C\n{\n    // field contract\n    int _f;\n}\n");
    }

    [Fact]
    public void Strip_DocCommentAtLine_RemovesEveryDocLine()
    {
        const string source = "class C\n{\n    /// <summary>\n    /// Gets the name.\n    /// </summary>\n    string Name { get; }\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 3 })
            .Should().Be("class C\n{\n    string Name { get; }\n}\n");
    }

    [Fact]
    public void Strip_LineCommentBlockAtLine_RemovesTheWholeBlock()
    {
        const string source = "class C\n{\n    // ── Section ──\n    // more of the block\n    int _f;\n\n    // another block\n    int _g;\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 3 })
            .Should().Be("class C\n{\n    int _f;\n\n    // another block\n    int _g;\n}\n");
    }

    [Fact]
    public void Strip_SectionDividerBetweenMembers_DoesNotLeaveDoubleBlankLines()
    {
        const string source = "class C\n{\n    int _f;\n\n    // ── Section ──\n\n    int _g;\n}\n";

        CommentStripper.Strip(source, allInline: false, new HashSet<int> { 5 })
            .Should().Be("class C\n{\n    int _f;\n\n    int _g;\n}\n");
    }

    [Fact]
    public void Strip_CommentMarkersInsideRawString_AreUntouched()
    {
        const string source = "class C\n{\n    string S = \"\"\"\n        // keep\n        \"\"\";\n}\n";

        CommentStripper.Strip(source, allInline: true, NoLines).Should().Be(source);
    }

    [Fact]
    public void Strip_CrLfLineEndings_ArePreserved()
    {
        const string source = "class C\r\n{\r\n    int _f = 1; // trailing\r\n    // own line\r\n    int _g;\r\n}\r\n";

        CommentStripper.Strip(source, allInline: true, NoLines)
            .Should().Be("class C\r\n{\r\n    int _f = 1;\r\n    // own line\r\n    int _g;\r\n}\r\n");
    }
}
