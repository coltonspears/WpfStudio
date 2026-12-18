using WpfStudio.Core.Debugging.DebugThreads;
using static WpfStudio.Core.Tests.DebugThreads.DebugThreadsStacks;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>The sentence at the top of the threads view: there when the pattern is clear, absent otherwise, and never a possible deadlock from one side alone, nor a proven one.</summary>
public sealed class DebugThreadsSummaryTests
{
    private static string Summary(params DebugThreadsThread[] threads) => DebugThreadsSummary.Describe(DebugThreadsGrouping.Analyze(new DebugThreadsSnapshot(1, threads, threads.Length), null));

    [Fact]
    public void TheUiThreadWaitingForATaskWhileThreadsWaitForItIsAPossibleDeadlock() =>
        Assert.Equal("The UI thread is blocked waiting for a task (in `OrdersViewModel.Load`) while 2 threads wait for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on.",
            Summary(UiBlockedOnTask(), WaitsForUi(7), WaitsForUi(8), IdlePoolThread(9)));

    [Fact]
    public void OneThreadWaitingForTheBlockedUiThreadIsAPossibleDeadlockInTheSingular() =>
        Assert.Equal("The UI thread is blocked waiting for a task (in `OrdersViewModel.Load`) while 1 thread waits for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on.",
            Summary(WaitsForUi(7), UiBlockedOnTask()));

    [Fact]
    public void TheUiThreadBlockedOnALockWhileAThreadWaitsForItIsAPossibleDeadlock() =>
        Assert.StartsWith("The UI thread is blocked waiting for a lock (in `MainWindow.Refresh`) while 1 thread waits for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on.",
            Summary(T(1, "Main Thread", Stack([F("System.Threading.Monitor.Enter(object obj)"), Src("Shop.MainWindow.Refresh()", "MainWindow.xaml.cs", 60)], ClickRouting, MessageLoop)), WaitsForUi(7)));

    [Fact]
    public void ThreadsWaitingForAnIdleUiThreadAreNoDeadlock() => Assert.Equal("", Summary(IdleUiThread(), WaitsForUi(7), WaitsForUi(8)));

    [Fact]
    public void ThreadsWaitingForABusyUiThreadAreNoDeadlock() =>
        Assert.Equal("", Summary(T(1, "Main Thread", Stack([Src("Shop.MainWindow.Recalculate()", "MainWindow.xaml.cs", 90)], ClickRouting, MessageLoop)), WaitsForUi(7)));

    [Fact]
    public void TheUiThreadBlockedAloneIsSaidWithoutADeadlock() =>
        Assert.Equal("The UI thread is blocked waiting for a task (in `OrdersViewModel.Load`).", Summary(UiBlockedOnTask(), IdlePoolThread(9)));

    [Fact]
    public void TheUiThreadSleepingNamesSleep() =>
        Assert.Equal("The UI thread is blocked in `Thread.Sleep` (in `MainWindow.Wait`).",
            Summary(T(1, "Main Thread", Stack([F("System.Threading.Thread.Sleep(int millisecondsTimeout)"), Src("Shop.MainWindow.Wait()", "MainWindow.xaml.cs", 70)], ClickRouting, MessageLoop))));

    [Fact]
    public void ASleepingUiThreadIsNoDeadlockEvenWithThreadsWaitingForIt() =>
        Assert.DoesNotContain("deadlock", Summary(T(1, "Main Thread", Stack([F("System.Threading.Thread.Sleep(int millisecondsTimeout)"), Src("Shop.MainWindow.Wait()", "MainWindow.xaml.cs", 70)], ClickRouting, MessageLoop)), WaitsForUi(7)), StringComparison.Ordinal);

    [Fact]
    public void ABlockedUiThreadWithoutItsOwnCodeOmitsWhere() =>
        Assert.Equal("The UI thread is blocked waiting for a signal.", Summary(T(1, "Main Thread", Stack(DispatcherInvokeWait.Take(2), [F("Vendor.Grid.Load()")], ClickRouting, MessageLoop))));

    [Fact]
    public void OneThreadWaitingForTheUiThreadAloneIsNotADeadlock() => Assert.Equal("", Summary(WaitsForUi(7), IdlePoolThread(9)));

    [Fact]
    public void AMainThreadStandsInForAUiThreadWhoseLoopWasNotRead()
    {
        // The loop is deeper than the frames read, so only the name says it is the main thread.
        var deep = new DebugThreadsThread(1, "Main Thread", [.. TaskResultWait, Src("Shop.OrdersViewModel.Load()", "OrdersViewModel.cs", 42)], IsTruncated: true);
        Assert.Contains("a possible deadlock, not proven", Summary(deep, WaitsForUi(7)), StringComparison.Ordinal);
        Assert.Equal("", Summary(deep));
    }

    [Fact]
    public void SeveralThreadsWaitingForLocksAreCountedWithoutNamingAnOwner()
    {
        Assert.Equal("3 threads wait for a lock.", Summary(IdleUiThread(), InLock(3), InLock(4), InLock(5)));
        Assert.Equal("", Summary(IdleUiThread(), InLock(3)));
    }

    [Fact]
    public void APossibleDeadlockAndLocksAreBothSaid() =>
        Assert.Equal("The UI thread is blocked waiting for a task (in `OrdersViewModel.Load`) while 1 thread waits for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on. 2 threads wait for a lock.",
            Summary(UiBlockedOnTask(), WaitsForUi(7), InLock(3), InLock(4)));

    [Fact]
    public void NoThreadsSayNothing() => Assert.Equal("", Summary());
}
