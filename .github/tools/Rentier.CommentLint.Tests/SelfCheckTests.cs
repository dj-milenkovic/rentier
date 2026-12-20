using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class SelfCheckTests
{
    private const string ORIGINAL = "class C\n{\n    int _f = 1; // one\n    int _g = 2; // two\n}\n";

    [Fact]
    public void SelfCheckFailure_ExactlyTheListedCommentRemoved_ReportsNoFailure()
    {
        var result = new StripResult(
            "class C\n{\n    int _f = 1;\n    int _g = 2; // two\n}\n",
            [new RemovedComment(3, CommentPlacement.Inline, "// one")]);

        Commands.SelfCheckFailure(ORIGINAL, result).Should().BeNull();
    }

    [Fact]
    public void SelfCheckFailure_ChangedToken_ReportsCodeChange()
    {
        var result = new StripResult(
            "class C\n{\n    int _f = 9;\n    int _g = 2; // two\n}\n",
            [new RemovedComment(3, CommentPlacement.Inline, "// one")]);

        Commands.SelfCheckFailure(ORIGINAL, result).Should().Contain("code would change at line 3");
    }

    [Fact]
    public void SelfCheckFailure_DroppedCommentNotListed_ReportsCommentMismatch()
    {
        var result = new StripResult(
            "class C\n{\n    int _f = 1;\n    int _g = 2;\n}\n",
            [new RemovedComment(3, CommentPlacement.Inline, "// one")]);

        Commands.SelfCheckFailure(ORIGINAL, result).Should().Contain("comments left are not the original ones");
    }

    [Fact]
    public void SelfCheckFailure_ListedCommentNotInOriginal_ReportsUnknownComment()
    {
        var result = new StripResult(
            "class C\n{\n    int _f = 1;\n    int _g = 2; // two\n}\n",
            [new RemovedComment(3, CommentPlacement.Inline, "// invented")]);

        Commands.SelfCheckFailure(ORIGINAL, result).Should().Contain("line 3 was not in the original");
    }
}
