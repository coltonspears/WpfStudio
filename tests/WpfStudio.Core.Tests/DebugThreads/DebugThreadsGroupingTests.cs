using WpfStudio.Core.Debugging.DebugThreads;
using static WpfStudio.Core.Tests.DebugThreads.DebugThreadsStacks;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>Grouping, filtering and the plain-text report of the threads list.</summary>
public sealed class DebugThreadsGroupingTests
{
    private static IReadOnlyList<DebugThreadsInfo> Sample() => DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(1,
        [UiBlockedOnTask(1), WaitsForUi(7), WaitsForUi(8), IdlePoolThread(9), IdlePoolThread(10), IdlePoolThread(11), InLock(12)], 7), Root);

    [Fact]
    public void WithoutGroupingEveryThreadIsInOneUntitledGroupInTheDebuggersOrder()
    {
        var group = Assert.Single(DebugThreadsGrouping.Group(Sample(), DebugThreadsGroupBy.None));
        Assert.Equal("", group.Title);
        Assert.Equal([1, 7, 8, 9, 10, 11, 12], group.Threads.Select(thread => thread.Id));
    }

    [Fact]
    public void NoThreadsMakeNoGroups() => Assert.Empty(DebugThreadsGrouping.Group([], DebugThreadsGroupBy.None));

    [Fact]
    public void GroupingByActivityPutsTheLargestGroupFirst()
    {
        var groups = DebugThreadsGrouping.Group(Sample(), DebugThreadsGroupBy.Activity);
        Assert.Equal(["Idle pool worker", "Waiting for the UI thread", "Waiting for a task: synchronous wait on asynchronous code", "Waiting for a lock"], groups.Select(group => group.Title));
        Assert.Equal([9, 10, 11], groups[0].Threads.Select(thread => thread.Id));
        Assert.Equal([7, 8], groups[1].Threads.Select(thread => thread.Id));
    }

    [Fact]
    public void GroupingByTopFrameUsesTheTopFrameWithSource()
    {
        var groups = DebugThreadsGrouping.Group(Sample(), DebugThreadsGroupBy.TopFrame);
        Assert.Equal("[Native Frames]", groups[0].Title);
        Assert.Equal("OrdersService.Report · OrdersService.cs:77", groups[1].Title);
        Assert.Equal([7, 8], groups[1].Threads.Select(thread => thread.Id));
        Assert.Equal(4, groups.Count);
    }

    [Fact]
    public void GroupingByWholeStackSeparatesStacksThatDifferBelowTheTop()
    {
        var other = T(13, "", Stack([Src("Shop.OrdersService.Report(int count)", "OrdersService.cs", 77)], [F("Some.Other.Caller()")]));
        var infos = DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(1, [WaitsForUi(7), WaitsForUi(8), other], 3), Root);
        Assert.Single(DebugThreadsGrouping.Group(infos, DebugThreadsGroupBy.TopFrame));
        var groups = DebugThreadsGrouping.Group(infos, DebugThreadsGroupBy.WholeStack);
        Assert.Equal(2, groups.Count);
        Assert.Equal("Same stack of 15 frames, ending in OrdersService.Report · OrdersService.cs:77", groups[0].Title);
    }

    [Theory]
    [InlineData("", 7)]
    [InlineData("7", 1)]
    [InlineData("pool", 6)]
    [InlineData("UI THREAD", 3)]
    [InlineData("Cache", 1)]
    [InlineData("OrdersViewModel", 1)]
    [InlineData("OrdersService.cs", 2)]
    [InlineData("idle 10", 1)]
    [InlineData("idle 7", 0)]
    [InlineData("idle worker", 3)]
    [InlineData("nothing-like-this", 0)]
    public void TheFilterFindsEveryWordInTheIdNameKindActivityOrFrames(string filter, int count) =>
        Assert.Equal(count, Sample().Count(thread => DebugThreadsGrouping.Matches(thread, filter, hideForeign: false)));

    [Fact]
    public void HidingForeignThreadsLeavesThoseWithCodeOfTheSolution() =>
        Assert.Equal([1, 7, 8, 12], Sample().Where(thread => DebugThreadsGrouping.Matches(thread, "", hideForeign: true)).Select(thread => thread.Id));

    [Fact]
    public void TheReportHasAHeaderPerThreadAndItsFramesIndented()
    {
        var infos = DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(7, [WaitsForUi(7), T(3, "", [F("System.Threading.Thread.Sleep(int millisecondsTimeout)"), Src("Shop.Poller.Run()", "Poller.cs", 15)])], 2), null);
        var report = DebugThreadsReport.Write(infos, 7, 2, "Summary sentence.").ReplaceLineEndings("\n");
        Assert.StartsWith("2 threads\nSummary sentence.\n\nThread 7 \".NET TP Worker\" · Pool worker · waiting for the UI thread (Dispatcher.Invoke) · current\n"
            + "    at System.Threading.WaitHandle.WaitOneNoCheck(int millisecondsTimeout, bool useTrueTimeout)\n", report, StringComparison.Ordinal);
        Assert.Contains("    at Shop.OrdersService.Report(int count) in C:\\src\\Shop\\OrdersService.cs:line 77\n", report, StringComparison.Ordinal);
        Assert.EndsWith("\nThread 3 · Other · sleeping (Thread.Sleep)\n    at System.Threading.Thread.Sleep(int millisecondsTimeout)\n    at Shop.Poller.Run() in C:\\src\\Shop\\Poller.cs:line 15\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReportSaysWhatWasNotRead()
    {
        var infos = DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(1, [new DebugThreadsThread(1, "Main Thread", [F("a")], IsTruncated: true), new DebugThreadsThread(2, "", [], Error: "The adapter timed out")], 340), null);
        var report = DebugThreadsReport.Write(infos, 1, 340, "").ReplaceLineEndings("\n");
        Assert.StartsWith("2 threads of 340\n\nThread 1 \"Main Thread\"", report, StringComparison.Ordinal);
        Assert.Contains("    at a\n    … deeper frames were not read\n", report, StringComparison.Ordinal);
        Assert.Contains("Thread 2 · Other · no managed frames\n    Stack not read: The adapter timed out\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ASingleThreadReportSaysOneThread() =>
        Assert.StartsWith("1 thread\n", DebugThreadsReport.Write(DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(1, [IdleUiThread()], 1), null), 1, 1, "").ReplaceLineEndings("\n"), StringComparison.Ordinal);
}
