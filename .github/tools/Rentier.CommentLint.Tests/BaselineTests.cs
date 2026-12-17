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

    [Fact]
    public async Task Baseline_LoadThenSave_IsByteIdentical()
    {
        using var repo = await TempRepo.CreateAsync();
        const string json = "{\n  \"B/x.cs\": 2,\n  \"a/y.cs\": 1\n}\n";
        repo.Write("in.json", json);

        var loaded = await Baseline.LoadAsync(Path.Combine(repo.Root, "in.json"), TestContext.Current.CancellationToken);
        await Baseline.SaveAsync(Path.Combine(repo.Root, "out.json"), loaded, TestContext.Current.CancellationToken);

        repo.ReadBytes("out.json").Should().Equal(repo.ReadBytes("in.json"));
    }

    [Fact]
    public async Task Baseline_Load_UsesOrdinalOrder()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("in.json", "{\n  \"B.cs\": 1,\n  \"a.cs\": 1\n}\n");

        var loaded = await Baseline.LoadAsync(Path.Combine(repo.Root, "in.json"), TestContext.Current.CancellationToken);

        loaded.Keys.Should().Equal("B.cs", "a.cs");
        loaded.Comparer.Should().Be(StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("{ \"a\\\\b.cs\": 1 }")]
    [InlineData("{ \"./a.cs\": 1 }")]
    [InlineData("{ \"a.cs\": 0 }")]
    [InlineData("{ \"a.cs\": -2 }")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{ \"a.cs\": 2, \"a.cs\": 1 }")]
    public async Task Baseline_KeyWithBackslashOrNonPositiveCount_IsMalformed(string json)
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("in.json", json);

        var act = () => Baseline.LoadAsync(Path.Combine(repo.Root, "in.json"), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidBaselineException>();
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
