using System.Diagnostics;
using WpfStudio.Core.Debugging.DebugThreads;
using static WpfStudio.Core.Tests.DebugThreads.DebugThreadsStacks;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>Parallel stacks as an outline: stacks merged from the bottom, branching where they part, runtime frames folded.</summary>
public sealed class DebugThreadsTreeTests
{
    private static DebugThreadsThread Thread(int id, params string[] topFirst) => T(id, "", [.. topFirst.Select(name => F(name))]);
    private static string[] Names(DebugThreadsNode node) => [.. node.Frames.Select(frame => frame.Frame.Name)];

    [Fact]
    public void NoThreadsMakeNoNodes() => Assert.Empty(DebugThreadsTree.Build([], 0));

    [Fact]
    public void AThreadWithoutFramesMakesNoNode() => Assert.Empty(DebugThreadsTree.Build([T(1, "", [])], 1));

    [Fact]
    public void ASingleThreadIsOneNodeOfItsWholeStackOutermostFirstTitledByItsName()
    {
        var node = Assert.Single(DebugThreadsTree.Build([T(1, "Main Thread", [F("c"), F("b"), F("a")])], 1));
        Assert.Equal(["a", "b", "c"], Names(node));
        Assert.Equal([0, 1, 2], node.Frames.Select(frame => frame.Depth));
        Assert.Equal("Main Thread", node.Title);
        Assert.Empty(node.Children);
        Assert.True(node.IsCurrentPath);
    }

    [Fact]
    public void IdenticalStacksMergeIntoOneNodeTitledByTheirCount()
    {
        var node = Assert.Single(DebugThreadsTree.Build([Thread(1, "c", "b", "a"), Thread(2, "c", "b", "a"), Thread(3, "c", "b", "a")], 9));
        Assert.Equal(["a", "b", "c"], Names(node));
        Assert.Equal("3 threads", node.Title);
        Assert.Empty(node.Children);
        Assert.False(node.IsCurrentPath);
    }

    [Fact]
    public void StacksThatPartAtTheTopShareTheirBottomAndBranch()
    {
        var root = Assert.Single(DebugThreadsTree.Build([Thread(1, "x", "b", "a"), Thread(2, "y", "b", "a"), Thread(3, "y", "b", "a")], 1));
        Assert.Equal(["a", "b"], Names(root));
        Assert.Equal("3 threads", root.Title);
        Assert.Equal(2, root.Children.Count);
        Assert.Equal(["y"], Names(root.Children[0])); // The larger branch first.
        Assert.Equal("2 threads", root.Children[0].Title);
        Assert.Equal(["x"], Names(root.Children[1]));
        Assert.True(root.IsCurrentPath);
        Assert.True(root.Children[1].IsCurrentPath);
        Assert.False(root.Children[0].IsCurrentPath);
    }

    [Fact]
    public void StacksThatPartAtTheBottomAreSeparateRoots()
    {
        var roots = DebugThreadsTree.Build([Thread(1, "b", "a"), Thread(2, "b", "z")], 2);
        Assert.Equal(2, roots.Count);
        Assert.Equal(["a", "b"], Names(roots[0]));
        Assert.Equal(["z", "b"], Names(roots[1]));
        Assert.True(roots[1].IsCurrentPath);
    }

    [Fact]
    public void AStackThatIsAPrefixOfAnotherEndsInTheSharedNode()
    {
        var root = Assert.Single(DebugThreadsTree.Build([Thread(1, "b", "a"), Thread(2, "c", "b", "a")], 1));
        Assert.Equal(["a", "b"], Names(root));
        Assert.Equal([1, 2], root.Threads.Select(thread => thread.Id));
        var child = Assert.Single(root.Children);
        Assert.Equal(["c"], Names(child));
        Assert.Equal(2, Assert.Single(child.Threads).Id);
        Assert.False(child.IsCurrentPath);
    }

    [Fact]
    public void FramesAtOtherLinesOfTheSameMethodPart()
    {
        var root = Assert.Single(DebugThreadsTree.Build([T(1, "", [Src("Shop.Cache.Get()", "Cache.cs", 12), F("a")]), T(2, "", [Src("Shop.Cache.Get()", "Cache.cs", 14), F("a")])], 1));
        Assert.Equal(2, root.Children.Count);
    }

    [Fact]
    public void ClickingAFrameSelectsTheCurrentThreadWhenItRunsThereElseTheFirst()
    {
        var root = Assert.Single(DebugThreadsTree.Build([Thread(4, "c", "b", "a"), Thread(5, "d", "c", "b", "a")], 5));
        var b = root.Frames[1];
        Assert.Equal((5, 2), root.Target(b, 5)); // Thread 5 has four frames; b is its third from the top.
        Assert.Equal((4, 1), root.Target(b, 99));
        var d = Assert.Single(root.Children).Frames[0];
        Assert.Equal((5, 0), root.Children[0].Target(d, 4));
    }

    [Fact]
    public void ConsecutiveRuntimeFramesFoldIntoOneLine()
    {
        var node = Assert.Single(DebugThreadsTree.Build([WaitsForUi(7)], 7));
        var lines = DebugThreadsTree.Lines(node.Frames, showRuntime: false);
        var folded = Assert.Single(lines, line => line.IsFolded);
        // From Thread.StartCallback up to Task.InnerInvoke: the pool's loop, the execution context and the task's own call.
        Assert.Equal("… 7 runtime frames", folded.Text);
        Assert.Same(lines[0], folded);
        Assert.Equal("Shop.OrdersService.<FetchAsync>d__4.MoveNext()", lines[1].Text);
        Assert.Equal(node.Frames.Count, lines.Sum(line => line.IsFolded ? line.Folded.Count : 1));
    }

    [Fact]
    public void ShowRuntimeFramesKeepsEveryFrame()
    {
        var node = Assert.Single(DebugThreadsTree.Build([WaitsForUi(7)], 7));
        var lines = DebugThreadsTree.Lines(node.Frames, showRuntime: true);
        Assert.Equal(node.Frames.Count, lines.Count);
        Assert.DoesNotContain(lines, line => line.IsFolded);
    }

    [Fact]
    public void ASingleRuntimeFrameIsNotFolded()
    {
        var lines = DebugThreadsTree.Lines([new(F("System.Runtime.CompilerServices.AsyncMethodBuilderCore.Start()"), 0), new(Src("Shop.Run()", "Run.cs", 1), 1)], showRuntime: false);
        Assert.Equal(2, lines.Count);
        Assert.DoesNotContain(lines, line => line.IsFolded);
    }

    [Fact]
    public void RuntimeFramesWithSourceAreNotFolded() =>
        Assert.False(DebugThreadsFrameNames.IsRuntimePlumbing(new DebugThreadsFrame("System.Runtime.CompilerServices.Foo.Bar()", @"C:\src\Foo.cs", 3)));

    [Theory]
    [InlineData("System.Runtime.CompilerServices.AsyncTaskMethodBuilder<int>.AsyncStateMachineBox<Shop.X>.MoveNext(System.Threading.Thread threadPoolThread)", true)]
    [InlineData("System.Threading.ExecutionContext.RunInternal(System.Threading.ExecutionContext executionContext, System.Threading.ContextCallback callback, object state)", true)]
    [InlineData("System.Threading.ThreadPoolWorkQueue.Dispatch()", true)]
    [InlineData("System.Threading.Tasks.Task.ExecuteEntryUnsafe(System.Threading.Thread threadPoolThread)", true)]
    [InlineData("System.Threading.Tasks.Task.Wait()", false)]
    [InlineData("System.Threading.Monitor.Enter(object obj)", false)]
    [InlineData("Shop.Runtime.CompilerServices.Helper.Run()", false)]
    public void RuntimePlumbingIsTheMachineryThatCarriesWork(string name, bool plumbing) => Assert.Equal(plumbing, DebugThreadsFrameNames.IsRuntimePlumbing(F(name)));

    [Fact]
    public void TwoHundredThreadsOfAHundredFramesAreAnalysedAndMergedWellUnderASecond()
    {
        var threads = Enumerable.Range(1, 200).Select(id => T(id, id % 3 == 0 ? "" : ".NET TP Worker",
            [.. Enumerable.Range(0, 100).Select(depth => depth < 60 ? F($"Lib.Layer{depth}.Run{id % 7}()") : Src($"Shop.Code.Step{depth}(int a)", "Code.cs", depth + (id % 5)))])).ToArray();
        var snapshot = new DebugThreadsSnapshot(1, threads, 200);
        var clock = Stopwatch.StartNew();
        var infos = DebugThreadsGrouping.Analyze(snapshot, Root);
        var tree = DebugThreadsTree.Build(threads, 1);
        var lines = Flatten(tree).Sum(node => DebugThreadsTree.Lines(node.Frames, showRuntime: false).Count);
        var groups = DebugThreadsGrouping.Group(infos, DebugThreadsGroupBy.WholeStack);
        var summary = DebugThreadsSummary.Describe(infos);
        var report = DebugThreadsReport.Write(infos, 1, 200, summary);
        clock.Stop();
        Assert.Equal(200, infos.Count);
        Assert.True(lines > 0 && groups.Count > 1 && report.Length > 100_000);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"Took {clock.Elapsed.TotalMilliseconds} ms");
    }

    private static IEnumerable<DebugThreadsNode> Flatten(IEnumerable<DebugThreadsNode> nodes) => nodes.SelectMany(node => Flatten(node.Children).Prepend(node));
}
