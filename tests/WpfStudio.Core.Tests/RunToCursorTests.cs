using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Core.Tests;

/// <summary>The temporary breakpoint behind Run to cursor: where it is sent, how its stop is recognised, and when it goes.</summary>
public sealed class RunToCursorTests
{
    private const string File = @"C:\src\Program.cs", Other = @"C:\src\Other.cs";

    [Fact]
    public void ItIsAddedOnlyToItsOwnFileAndOnlyWhenNoBreakpointStopsOnItsLine()
    {
        var run = new RunToCursor();
        Assert.False(run.NeedsOwnBreakpoint(File, []));
        run.Start(File, 12);
        Assert.True(run.NeedsOwnBreakpoint(File, [3, 40]));
        Assert.True(run.NeedsOwnBreakpoint(File.ToLowerInvariant(), []));
        Assert.False(run.NeedsOwnBreakpoint(File, [12]));
        Assert.False(run.NeedsOwnBreakpoint(Other, []));
        Assert.False(run.NeedsOwnBreakpoint(null, []));
    }

    [Fact]
    public void AStopIsItsByTheAdaptersIdOrByTheLineItBoundTo()
    {
        var run = new RunToCursor();
        Assert.False(run.IsReached(File, 12, new HashSet<int>()));
        run.Start(File, 12);
        Assert.True(run.IsReached(File, 12, new HashSet<int>()));
        Assert.False(run.IsReached(File, 13, new HashSet<int>()));
        run.Bound(105, 13, verified: true);
        Assert.Equal((105, 13, true), (run.Target!.AdapterId, run.Target.BoundLine, run.Target.Verified));
        Assert.True(run.IsReached(File, 13, new HashSet<int>()));
        Assert.True(run.IsReached(Other, 80, new HashSet<int> { 105 }));
        Assert.False(run.IsReached(Other, 13, new HashSet<int> { 4 }));
        Assert.False(run.IsReached(File, 0, new HashSet<int>()));
    }

    [Fact]
    public void StartingAgainReplacesTheTargetAndFinishingEndsIt()
    {
        var run = new RunToCursor();
        Assert.Null(run.Start(File, 12));
        var first = run.Target;
        var replaced = run.Start(Other, 7);
        Assert.Same(first, replaced);
        Assert.Equal((Other, 7), (run.Target!.Path, run.Target.Line));
        Assert.Null(run.Target.AdapterId);
        Assert.Equal(Other, run.Finish()?.Path);
        Assert.Null(run.Target);
        Assert.Null(run.Finish());
        Assert.False(run.NeedsOwnBreakpoint(Other, []));
        run.Bound(1, 2, verified: true); // Nothing to bind once finished.
        Assert.Null(run.Target);
    }

    [Fact]
    public void ALineWithoutCodeBindsToTheNextAndAnUnplacedBreakpointHasNoBoundLine()
    {
        var run = new RunToCursor();
        run.Start(File, 12);
        run.Bound(null, 0, verified: false);
        Assert.Null(run.Target!.BoundLine);
        Assert.False(run.Target.Verified);
        Assert.True(run.IsReached(File, 12, new HashSet<int> { 9 }));
    }
}
