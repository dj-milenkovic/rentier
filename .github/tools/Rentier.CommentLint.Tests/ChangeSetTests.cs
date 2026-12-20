using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class ChangeSetTests
{
    [Fact]
    public void ChangeSet_TypeChangedUnmergedUnknown_AreNotAllowed()
    {
        var changes = ChangeSet.Parse("T\0a.cs\0U\0b.cs\0X\0c.cs\0Q\0d.cs\0D\0e.cs\0", "");

        changes.Select(ChangeSet.Finding).Should().Equal(
            "type changed: a.cs",
            "unmerged: b.cs",
            "unknown status X: c.cs",
            "unknown status Q: d.cs",
            "deleted file: e.cs");
    }

    [Fact]
    public void ChangeSet_ModifiedAndAdded_HaveNoFinding()
    {
        var changes = ChangeSet.Parse("M\0a.cs\0A\0b.cs\0", "c.cs\0");

        changes.Should().Equal(new Change('M', "a.cs"), new Change('A', "b.cs"), new Change('A', "c.cs"));
        changes.Select(ChangeSet.Finding).Should().AllSatisfy(finding => finding.Should().BeNull());
    }

    [Fact]
    public void ChangeSet_RenameOrCopyRecord_ConsumesBothPathsAndIsUnknown()
    {
        var changes = ChangeSet.Parse("R100\0old.cs\0new.cs\0M\0a.cs\0", "");

        changes.Should().Equal(new Change('R', "new.cs"), new Change('M', "a.cs"));
        ChangeSet.Finding(changes[0]).Should().Be("unknown status R: new.cs");
    }

    [Fact]
    public void ChangeSet_PathWithSpacesAndNonAscii_IsKeptVerbatim()
    {
        var changes = ChangeSet.Parse("M\0src/my file č.cs\0", "");

        changes.Should().ContainSingle().Which.Path.Should().Be("src/my file č.cs");
    }

    [Theory]
    [InlineData("toolsX/a.cs")]
    [InlineData("tools/a.cs")]
    public void IsAllowedAdded_DirectoryWithoutTrailingSlash_AllowsNothing(string path)
    {
        ChangeSet.IsAllowedAdded(new Change('A', path), ["tools"]).Should().BeFalse();
    }

    [Theory]
    [InlineData('A', "tools/a.cs", true)]
    [InlineData('A', "toolsX/a.cs", false)]
    [InlineData('M', "tools/a.cs", false)]
    public void IsAllowedAdded_DirectoryWithTrailingSlash_AllowsOnlyAddedFilesInThatSubtree(char status, string path, bool expected)
    {
        ChangeSet.IsAllowedAdded(new Change(status, path), ["tools/"]).Should().Be(expected);
    }
}
