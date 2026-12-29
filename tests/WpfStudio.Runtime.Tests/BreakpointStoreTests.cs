using System.Text.Json;
using System.Windows.Threading;
using WpfStudio.Contracts.Debugging;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

public sealed class BreakpointStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-BreakpointStore-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

    [Fact]
    public async Task BreakpointsAndWatchesSurviveAReload()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\App");
        store.Breakpoints.Add(new BreakpointViewModel { Path = @"C:\work\App\a.cs", Line = 3, Condition = "x > 1", Enabled = false, HitCondition = ">=2", LogMessage = "at {x}" });
        store.Toggle(@"C:\work\App\b.cs", 9);
        store.WatchExpressions.Add("x");
        store.Pinned.Add(new(@"C:\work\App\a.cs", 7, "order.Total"));
        await store.SaveAsync();

        var again = new BreakpointStore(directory);
        await again.LoadAsync(@"c:\WORK\app"); // The same workspace on a case-insensitive file system.
        Assert.Equal(["x"], again.WatchExpressions);
        Assert.Equal([new(@"C:\work\App\a.cs", 7, "order.Total")], again.Pinned);
        Assert.Equal(2, again.Breakpoints.Count);
        var first = again.Breakpoints[0];
        Assert.Equal((@"C:\work\App\a.cs", 3, "x > 1", false, ">=2", "at {x}"), (first.Path, first.Line, first.Condition, first.Enabled, first.HitCondition, first.LogMessage));
        var second = again.Breakpoints[1];
        Assert.Equal((@"C:\work\App\b.cs", 9, "", true, "", ""), (second.Path, second.Line, second.Condition, second.Enabled, second.HitCondition, second.LogMessage));
    }

    [Fact]
    public async Task ExceptionSettingsSurviveAReloadAndAnOlderFileKeepsTheDefaults()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\App");
        Assert.Equal(ExceptionBreakSettings.Default, store.ExceptionSettings);
        store.ExceptionSettings = new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.OnlyListed, Types = ["System.InvalidOperationException"], BreakWhenUserUnhandled = false };
        await store.SaveAsync();

        var again = new BreakpointStore(directory);
        await again.LoadAsync(@"C:\work\App");
        var settings = again.ExceptionSettings;
        Assert.Equal((true, ThrownExceptionScope.OnlyListed, false), (settings.BreakWhenThrown, settings.ThrownScope, settings.BreakWhenUserUnhandled));
        Assert.Equal(["System.InvalidOperationException"], settings.Types);

        // A file saved before exception settings existed has no member for them.
        var file = Assert.Single(Directory.GetFiles(directory, "*.json"));
        await File.WriteAllTextAsync(file, """{"Breakpoints":[],"Watches":["x"]}""");
        await again.LoadAsync(@"C:\work\App");
        Assert.Equal(["x"], again.WatchExpressions);
        Assert.Equal(ExceptionBreakSettings.Default, again.ExceptionSettings);
    }

    [Fact]
    public async Task FunctionBreakpointsSurviveAReload()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\App");
        store.FunctionBreakpoints.Add(new FunctionBreakpointViewModel { Name = "Order.Save", Condition = "total > 10" });
        store.FunctionBreakpoints.Add(new FunctionBreakpointViewModel { Name = "App.dll!Load", Enabled = false });
        await store.SaveAsync();

        var again = new BreakpointStore(directory);
        await again.LoadAsync(@"C:\work\App");
        Assert.Equal([("Order.Save", "total > 10", true), ("App.dll!Load", "", false)], again.FunctionBreakpoints.Select(item => (item.Name, item.Condition, item.Enabled)));
        Assert.All(again.FunctionBreakpoints, item => Assert.Equal("Pending", item.Status));
        await again.LoadAsync(@"C:\work\Other");
        Assert.Empty(again.FunctionBreakpoints);
    }

    [Fact]
    public async Task EachWorkspaceHasItsOwnState()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\One");
        store.Toggle(@"C:\work\One\a.cs", 1);
        store.WatchExpressions.Add("one");
        await store.SaveAsync();
        await store.LoadAsync(@"C:\work\Two");
        Assert.Empty(store.Breakpoints);
        Assert.Empty(store.WatchExpressions);
    }

    [Fact]
    public async Task SavingBeforeAWorkspaceIsOpenWritesNothing()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 1);
        await store.SaveAsync();
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task AnUnreadableFileIsReportedAndLeavesTheStoreEmpty()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\App");
        store.Toggle(@"C:\work\App\a.cs", 1);
        await store.SaveAsync();
        var file = Assert.Single(Directory.GetFiles(directory));
        await File.WriteAllTextAsync(file, "{ not json");
        await Assert.ThrowsAnyAsync<JsonException>(() => store.LoadAsync(@"C:\work\App"));
        Assert.Empty(store.Breakpoints);
    }

    [Fact]
    public async Task AnOlderFileWithoutTheNewerFieldsStillLoads()
    {
        var store = new BreakpointStore(directory);
        await store.LoadAsync(@"C:\work\App");
        await store.SaveAsync();
        var file = Assert.Single(Directory.GetFiles(directory));
        await File.WriteAllTextAsync(file, """{"Breakpoints":[{"Path":"C:\\a.cs","Line":4}],"Watches":["w"]}""");
        await store.LoadAsync(@"C:\work\App");
        var breakpoint = Assert.Single(store.Breakpoints);
        Assert.Equal(("C:\\a.cs", 4, "", ""), (breakpoint.Path, breakpoint.Line, breakpoint.Condition, breakpoint.HitCondition));
    }

    [Fact]
    public Task SavesThatOverlapOnTheUiThreadAllCompleteAndLeaveNoTemporaryFiles()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    var store = new BreakpointStore(directory);
                    await store.LoadAsync(@"C:\work\App");
                    await Task.WhenAll(Enumerable.Range(1, 20).Select(line => { store.Toggle(@"C:\work\App\a.cs", line); return store.SaveAsync(); }));
                    var saved = new BreakpointStore(directory);
                    await saved.LoadAsync(@"C:\work\App");
                    Assert.Equal(20, saved.Breakpoints.Count);
                    Assert.Single(Directory.GetFiles(directory));
                    result.TrySetResult();
                }
                catch (Exception exception) { result.TrySetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task ASaveInProgressFinishesInItsOwnWorkspaceBeforeAnotherOpens()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource? hold = release;
        var store = new BreakpointStore(directory)
        {
            WriteFile = async (path, text) =>
            {
                if (Interlocked.Exchange(ref hold, null) is { } held) await held.Task;
                await File.WriteAllTextAsync(path, text);
            }
        };
        await store.LoadAsync(@"C:\work\One");
        store.Toggle(@"C:\work\One\a.cs", 1);
        var saving = store.SaveAsync();
        var opening = store.LoadAsync(@"C:\work\Two");
        await Task.WhenAny(opening, Task.Delay(300));
        release.SetResult();
        await Task.WhenAll(saving, opening);
        Assert.Empty(store.Breakpoints);
        var one = new BreakpointStore(directory);
        await one.LoadAsync(@"C:\work\One");
        Assert.Equal(1, Assert.Single(one.Breakpoints).Line);
    }

    [Fact]
    public void TogglingRemovesTheSameLineWhateverThePathCase()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 1);
        store.Toggle(@"C:\A.CS", 2);
        store.Toggle(@"C:\A.CS", 1);
        Assert.Equal(2, Assert.Single(store.Breakpoints).Line);
    }

    [Fact]
    public void FilesAreDistinctAndEnabledInSkipsDisabledOnes()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 1);
        store.Toggle(@"C:\A.cs", 2);
        store.Toggle(@"C:\b.cs", 3);
        store.Breakpoints[0].Enabled = false;
        Assert.Equal([@"C:\a.cs", @"C:\b.cs"], store.Files);
        Assert.Equal(2, Assert.Single(store.EnabledIn(@"C:\a.cs")).Line);
    }

    [Fact]
    public void AHitPrefersTheAdaptersIdOverTheLine()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 5);
        store.Toggle(@"C:\b.cs", 9);
        store.Breakpoints[1].AdapterId = 42;
        Assert.Same(store.Breakpoints[1], store.FindHit(new HashSet<int> { 42 }, @"C:\a.cs", 5));
        Assert.Same(store.Breakpoints[0], store.FindHit(new HashSet<int>(), @"C:\A.CS", 5));
        store.Breakpoints[0].BoundLine = 6;
        Assert.Null(store.FindHit(new HashSet<int>(), @"C:\a.cs", 5));
        Assert.Same(store.Breakpoints[0], store.FindHit(new HashSet<int>(), @"C:\a.cs", 6));
        store.Breakpoints[0].Enabled = false;
        Assert.Null(store.FindHit(new HashSet<int>(), @"C:\a.cs", 6));
    }

    [Fact]
    public void BreakpointsStayWithTheirStatementsWhileARunningProgramKeepsItsLines()
    {
        const string before = "one\ntwo\nthree\nfour\n", after = "zero\none\ntwo\nmore\nthree\nfour\n";
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 1);
        store.Toggle(@"C:\a.cs", 3);
        store.Toggle(@"C:\b.cs", 3);
        var third = store.Breakpoints[1];
        third.Apply(new DapBreakpoint(null, true, null, 4, null));

        Assert.Equal(BreakpointMoves.Moved, store.Follow(@"C:\A.cs", before, after, running: true));
        Assert.Equal([2, 5, 3], store.Breakpoints.Select(item => item.Line));
        Assert.Equal((3, 6, 4), (third.ProgramLine, third.BoundLine, third.BoundProgramLine));
        Assert.Equal(3, third.ToRequest().Line);
        Assert.Equal(5, third.ToModel().Line);
        // The program stops where it was built to, and answers in its own lines.
        Assert.Same(third, store.FindHit(new HashSet<int>(), @"C:\a.cs", 4));
        third.ApplyChange(new DapBreakpoint(null, true, null, 3, @"C:\a.cs"));
        Assert.Equal(5, third.BoundLine);
        Assert.Equal([third], store.Matching(new DapBreakpoint(null, true, null, 3, @"C:\a.cs")));

        store.MarkPending();
        Assert.Equal(5, third.ProgramLine);
        Assert.Equal(BreakpointMoves.None, store.Follow(@"C:\a.cs", after, after + "five\n", running: false));
    }

    [Fact]
    public void OfTwoBreakpointsWhoseLinesBecomeOneTheFirstIsKept()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 2);
        store.Toggle(@"C:\a.cs", 3);
        store.Breakpoints[0].Condition = "kept";
        Assert.True(store.Follow(@"C:\a.cs", "one\ntwo\nthree\nfour\n", "one\nfour\n", running: false).HasFlag(BreakpointMoves.Joined));
        var left = Assert.Single(store.Breakpoints);
        Assert.Equal(("kept", 2), (left.Condition, left.Line));
    }

    [Fact]
    public void BreakpointsGoWithARenamedFile()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\work\Order.cs", 4);
        store.Toggle(@"C:\work\Other.cs", 4);
        store.Pinned.Add(new(@"C:\work\Order.cs", 6, "total"));
        Assert.True(store.FollowMoves([new(@"C:\work\Order.cs", @"C:\work\Invoice.cs", false)]));
        Assert.Equal([@"C:\work\Invoice.cs", @"C:\work\Other.cs"], store.Files);
        Assert.Equal(@"C:\work\Invoice.cs", Assert.Single(store.Pinned).Path);
        Assert.False(store.FollowMoves([new(@"C:\work\Order.cs", @"C:\work\Again.cs", false)]));
    }

    [Fact]
    public void AChangeMatchesByIdOrBySourceLine()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 5);
        store.Toggle(@"C:\b.cs", 9);
        store.Breakpoints[1].AdapterId = 42;
        Assert.Equal([store.Breakpoints[0]], store.Matching(new DapBreakpoint(null, true, null, 5, @"C:\A.cs")));
        Assert.Equal([store.Breakpoints[1]], store.Matching(new DapBreakpoint(42, true, null, 100, "")));
        Assert.Empty(store.Matching(new DapBreakpoint(7, true, null, 5, @"C:\other.cs")));
    }

    [Fact]
    public void SessionStateResets()
    {
        var store = new BreakpointStore(directory);
        store.Toggle(@"C:\a.cs", 5);
        var breakpoint = store.Breakpoints[0];
        breakpoint.Apply(new DapBreakpoint(3, true, null, 6, null));
        breakpoint.HitCount = 4;
        Assert.Equal(("Bound", 3, 6), (breakpoint.Status, breakpoint.AdapterId, breakpoint.BoundLine));
        store.ResetForSession();
        Assert.Equal((0, null, null), (breakpoint.HitCount, breakpoint.AdapterId, breakpoint.BoundLine));
        store.MarkPending();
        Assert.Equal("Pending", breakpoint.Status);
    }

    [Fact]
    public void BreakpointAnswersSetTheStatusTheUserSees()
    {
        var breakpoint = new BreakpointViewModel { Path = @"C:\a.cs", Line = 5 };
        breakpoint.Apply(new DapBreakpoint(null, false, null, 0, null));
        Assert.Equal(("Unbound · symbols not loaded", null, null), (breakpoint.Status, breakpoint.AdapterId, breakpoint.BoundLine));
        breakpoint.Apply(new DapBreakpoint(1, false, "no code here", 7, null));
        Assert.Equal(("no code here", 1, 7), (breakpoint.Status, breakpoint.AdapterId, breakpoint.BoundLine));
        breakpoint.ApplyChange(new DapBreakpoint(1, false, null, 0, ""));
        Assert.Equal(("Unbound", 7), (breakpoint.Status, breakpoint.BoundLine));
        breakpoint.ApplyChange(new DapBreakpoint(1, true, null, 8, ""));
        Assert.Equal(("Bound", 8), (breakpoint.Status, breakpoint.BoundLine));
    }
}
