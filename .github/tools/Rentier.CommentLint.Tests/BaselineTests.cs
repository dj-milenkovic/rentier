using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class BaselineTests
{
    [Fact]
    public void Compare_FileGrewBeyondBaseline_IsReported()
    {
        var diffs = Baseline.Compare(Counts(("a.cs", 2)), Counts(("a.cs", 3)));

        diffs.Should().ContainSingle().Which.Should().Be(new BaselineDiff("a.cs", 2, 3));
    }

    [Fact]
    public void Compare_NewFileWithInlineComments_IsReportedAgainstZero()
    {
        var diffs = Baseline.Compare(Counts(), Counts(("new.cs", 1)));

        diffs.Should().ContainSingle().Which.Should().Be(new BaselineDiff("new.cs", 0, 1));
    }

    [Fact]
    public void Compare_FileShrank_IsReportedSoTheBaselineCanBeTightened()
    {
        var diffs = Baseline.Compare(Counts(("a.cs", 3)), Counts(("a.cs", 1)));

        diffs.Should().ContainSingle().Which.Should().Be(new BaselineDiff("a.cs", 3, 1));
    }

    [Fact]
    public void Compare_UnchangedCounts_ReportsNothing()
    {
        Baseline.Compare(Counts(("a.cs", 2)), Counts(("a.cs", 2))).Should().BeEmpty();
    }

    [Fact]
    public void FromScan_FilesWithoutInlineComments_AreLeftOut()
    {
        var scan = new Dictionary<string, IReadOnlyList<Comment>>
        {
            ["clean.cs"] = [new Comment(1, "/// doc", CommentPlacement.Declaration)],
            ["dirty.cs"] = [new Comment(3, "// x", CommentPlacement.Inline), new Comment(4, "// y", CommentPlacement.Inline)],
        };

        Baseline.FromScan(scan).Should().BeEquivalentTo(Counts(("dirty.cs", 2)));
    }

    private static SortedDictionary<string, int> Counts(params (string Path, int Count)[] entries)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (path, count) in entries)
        {
            counts[path] = count;
        }

        return counts;
    }
}
