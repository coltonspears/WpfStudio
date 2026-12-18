using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

public sealed class GitGraphLanesTests
{
    private static GitGraphCommit C(string id, params string[] parents) => new(id, parents);

    private static string[] Rows(params GitGraphCommit[] commits)
    {
        var layout = GitGraphLayout.Empty.Extend(commits);
        return [.. commits.Select(commit => layout.RowOf(commit.Id)!.ToString())];
    }

    [Fact]
    public void LinearHistoryStaysInOneLane()
    {
        Assert.Equal(["0:0 [] [0>0:0]", "0:0 [0>0:0] [0>0:0]", "0:0 [0>0:0] []"], Rows(C("c3", "c2"), C("c2", "c1"), C("c1")));
    }

    [Fact]
    public void MergeOpensALaneForItsSecondParentThatEndsWhereTheLinesMeet()
    {
        var rows = Rows(C("m", "a", "b"), C("a", "base"), C("b", "base"), C("base"));

        Assert.Equal(["0:0 [] [0>0:0 0>1:1]", "0:0 [0>0:0 1>1:1] [0>0:0 1>1:1]", "1:1 [0>0:0 1>1:1] [0>0:0 1>1:1]", "0:0 [0>0:0 1>0:1] []"], rows);
        var layout = GitGraphLayout.Empty.Extend([C("m", "a", "b"), C("a", "base"), C("b", "base"), C("base")]);
        Assert.True(layout.RowOf("m")!.IsMerge);
        Assert.False(layout.RowOf("a")!.IsMerge);
        Assert.Equal(2, layout.Width);
    }

    [Fact]
    public void OctopusMergeOpensALanePerExtraParent()
    {
        var rows = Rows(C("o", "a", "b", "c"), C("a"), C("b"), C("c"));

        Assert.Equal(["0:0 [] [0>0:0 0>1:1 0>2:2]", "0:0 [0>0:0 1>1:1 2>2:2] [1>1:1 2>2:2]", "1:1 [1>1:1 2>2:2] [2>2:2]", "2:2 [2>2:2] []"], rows);
    }

    [Fact]
    public void TwoRootsEachEndTheirLine()
    {
        Assert.Equal(["0:0 [] []", "0:1 [] []"], Rows(C("x"), C("y")));
        // A merge of two unrelated histories: both lines end in their own root.
        Assert.Equal(["0:0 [] [0>0:0 0>1:1]", "0:0 [0>0:0 1>1:1] [1>1:1]", "1:1 [1>1:1] []"], Rows(C("m", "x", "y"), C("x"), C("y")));
    }

    [Fact]
    public void ABranchWhoseNewerCommitsAreNotListedStartsWithoutALineAbove()
    {
        // Nothing listed leads to "b", and the parents of both are beyond the page: their lines run off the bottom.
        var rows = Rows(C("a", "z"), C("b", "y"));

        Assert.Equal(["0:0 [] [0>0:0]", "1:1 [0>0:0] [0>0:0 1>1:1]"], rows);
    }

    [Fact]
    public void LanesBeyondTwelveCollapseIntoACount()
    {
        var tips = Enumerable.Range(0, 15).Select(index => C("t" + index, "p" + index)).ToArray();
        var layout = GitGraphLayout.Empty.Extend(tips);

        Assert.Equal(15, layout.Width);
        Assert.Equal(GitGraphLanes.MaximumLanes + 1, layout.Columns);
        Assert.Equal(0, layout.RowOf("t11")!.Overflow(GitGraphLanes.MaximumLanes));
        Assert.Equal(1, layout.RowOf("t12")!.Overflow(GitGraphLanes.MaximumLanes));
        Assert.Equal(3, layout.RowOf("t14")!.Overflow(GitGraphLanes.MaximumLanes));
        Assert.Equal(GitGraphLanes.MaximumLanes, GitGraphLayout.Empty.Extend(tips[..12]).Columns);
    }

    [Fact]
    public void AppendingAPageKeepsEveryRowAndColour()
    {
        GitGraphCommit[] all =
        [
            C("m2", "m1", "f2"), C("f2", "f1"), C("m1", "base", "g1"), C("g1", "base"), C("f1", "base"), C("base", "root"), C("side"), C("root"),
        ];
        var whole = GitGraphLayout.Empty.Extend(all);
        var first = GitGraphLayout.Empty.Extend(all[..3]);
        var paged = first.Extend(all);

        Assert.Equal(all.Select(commit => whole.RowOf(commit.Id)!.ToString()), all.Select(commit => paged.RowOf(commit.Id)!.ToString()));
        Assert.Equal(all.Take(3).Select(commit => first.RowOf(commit.Id)!.ToString()), all.Take(3).Select(commit => paged.RowOf(commit.Id)!.ToString()));
        Assert.Equal(whole.Width, paged.Width);
        Assert.Same(paged, paged.Extend(all));
        Assert.Null(first.RowOf("root"));
    }

    [Fact]
    public void AChangedHistoryIsComputedAgain()
    {
        var before = GitGraphLayout.Empty.Extend([C("a", "b"), C("b")]);
        var after = before.Extend([C("new", "a"), C("a", "b"), C("b")]);

        Assert.Equal(3, after.Count);
        Assert.Equal("0:0 [] [0>0:0]", after.RowOf("new")!.ToString());
        Assert.Equal("0:0 [0>0:0] [0>0:0]", after.RowOf("a")!.ToString());
    }

    [Fact]
    public void ParentsAreReadFromTheHistoryRecord()
    {
        var history = GitOutput.ParseHistory("abc\0abc\0Ada\02026-12-17T12:00:00+00:00\0Merge\0\0p1 p2\0\ndef\0def\0Ada\02026-12-16T12:00:00+00:00\0Root\0\0\0");

        Assert.Equal(["p1", "p2"], GitGraphCommit.From(history[0]).Parents);
        Assert.Equal(2, history[0].ParentCount);
        Assert.Empty(GitGraphCommit.From(history[1]).Parents);
    }
}
