using WpfStudio.Core.Debugging.DebugThreads;
using static WpfStudio.Core.Tests.DebugThreads.DebugThreadsStacks;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>Reading the debugger's frame names, and deciding what each thread is.</summary>
public sealed class DebugThreadsNamesAndKindsTests
{
    [Theory]
    [InlineData("System.Threading.Monitor.Enter(object obj, ref bool lockTaken)", "System.Threading.Monitor.Enter")]
    [InlineData("System.Private.CoreLib.dll!System.Threading.Monitor.Enter(object)", "System.Threading.Monitor.Enter")]
    [InlineData("System.Threading.Tasks.Task<System.Collections.Generic.List<int>>.get_Result()", "System.Threading.Tasks.Task.get_Result")]
    [InlineData("System.Threading.Tasks.Task`1[[System.Int32, System.Private.CoreLib]].get_Result()", "System.Threading.Tasks.Task.get_Result")]
    [InlineData("System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart()", "System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart")]
    [InlineData("Shop.OrdersViewModel.<LoadAsync>d__5.MoveNext()", "Shop.OrdersViewModel.<LoadAsync>d__5.MoveNext")]
    [InlineData("[Native Frames]", "[Native Frames]")]
    [InlineData("  Shop.App.Main()  ", "Shop.App.Main")]
    public void NamesAreReadWithoutModuleParametersAndGenericArguments(string name, string normalized) => Assert.Equal(normalized, DebugThreadsFrameNames.Normalize(name));

    [Theory]
    [InlineData("Shop.OrdersViewModel.Load()", "OrdersViewModel.Load")]
    [InlineData("Shop.OrdersViewModel.<LoadAsync>d__5.MoveNext()", "OrdersViewModel.LoadAsync")]
    [InlineData("Shop.OrdersViewModel.<>c.<Load>b__3_0(int x)", "OrdersViewModel.Load")]
    [InlineData("Shop.OrdersViewModel.<>c__DisplayClass3_0.<Load>b__1()", "OrdersViewModel.Load")]
    [InlineData("Shop.OrdersViewModel.<Load>g__Sum|3_0(int a)", "OrdersViewModel.Sum")]
    [InlineData("Program.<Main>$(string[] args)", "Program.Main")]
    [InlineData("Main()", "Main")]
    [InlineData("Shop.Orders..ctor(int id)", "Orders..ctor")]
    public void ShortNamesAreTheTypeAndTheMethodAsWritten(string name, string shortName) => Assert.Equal(shortName, DebugThreadsFrameNames.Short(name));

    [Theory]
    [InlineData("System.Threading.Monitor.Enter", "System.Threading.Monitor.Enter*", true)]
    [InlineData("Monitor.Enter", "System.Threading.Monitor.Enter*", true)]
    [InlineData("PortableThreadPool.WorkerThread.WorkerDoWork", "System.Threading.PortableThreadPool.WorkerThread.WorkerDoWork", true)]
    [InlineData("Shop.Monitor.Enter", "System.Threading.Monitor.Enter*", false)]
    [InlineData("System.Threading.MonitorEx.Enter", "System.Threading.Monitor.Enter*", false)]
    [InlineData("System.Threading.Monitor.IsEntered", "System.Threading.Monitor.Enter*", false)]
    [InlineData("Enter", "System.Threading.Monitor.Enter*", false)]
    public void RulesMatchTheirTypeAndMethodOnly(string normalized, string rule, bool matches) => Assert.Equal(matches, DebugThreadsFrameNames.Matches(normalized, rule));

    [Fact]
    public void AThreadRunningADispatcherIsTheUiThread() => Assert.Equal(DebugThreadsKind.Ui, DebugThreadsKinds.Decide(IdleUiThread()));

    [Fact]
    public void AUiThreadBlockedInAHandlerIsStillTheUiThread() => Assert.Equal(DebugThreadsKind.Ui, DebugThreadsKinds.Decide(UiBlockedOnTask()));

    [Fact]
    public void TheMainThreadOfAConsoleProgramIsTheMainThread()
    {
        Assert.Equal(DebugThreadsKind.Main, DebugThreadsKinds.Decide(T(1, "", [F("System.Console.ReadLine()"), Src("Shop.Cli.Main(string[] args)", "Cli.cs", 6)])));
        Assert.Equal(DebugThreadsKind.Main, DebugThreadsKinds.Decide(T(1, "", [Src("Program.<Main>$(string[] args)", "Program.cs", 3), F("[Native Frames]")])));
        Assert.Equal(DebugThreadsKind.Main, DebugThreadsKinds.Decide(T(1, "Main Thread", [])));
    }

    [Fact]
    public void PoolThreadsAreKnownByTheirNameOrTheirLoop()
    {
        Assert.Equal(DebugThreadsKind.PoolWorker, DebugThreadsKinds.Decide(T(5, ".NET TP Worker", [])));
        Assert.Equal(DebugThreadsKind.PoolWorker, DebugThreadsKinds.Decide(T(5, "", IdlePool)));
        Assert.Equal(DebugThreadsKind.PoolWorker, DebugThreadsKinds.Decide(T(5, "<No Name>", Stack([Src("Shop.Report.Compute()", "Report.cs", 5)], PoolWorkItem))));
    }

    [Fact]
    public void TheFinalizerAndTimerThreadsAreKnown()
    {
        Assert.Equal(DebugThreadsKind.Finalizer, DebugThreadsKinds.Decide(T(2, ".NET Finalizer", [F("[Native Frames]")])));
        Assert.Equal(DebugThreadsKind.Finalizer, DebugThreadsKinds.Decide(T(2, "", [F("System.GC.RunFinalizers()")])));
        Assert.Equal(DebugThreadsKind.Timer, DebugThreadsKinds.Decide(T(9, ".NET Timer", [])));
        Assert.Equal(DebugThreadsKind.Timer, DebugThreadsKinds.Decide(T(9, "", [F("System.Threading.WaitHandle.WaitOneNoCheck(int millisecondsTimeout)"), F("System.Threading.TimerQueue.TimerThread()")])));
    }

    [Fact]
    public void AThreadTheProgramNamedIsNamedAndOneWithoutANameIsOther()
    {
        Assert.Equal(DebugThreadsKind.Named, DebugThreadsKinds.Decide(T(11, "Log writer", [Src("Shop.Log.Pump()", "Log.cs", 30), F("System.Threading.Thread.StartCallback()")])));
        Assert.Equal(DebugThreadsKind.Other, DebugThreadsKinds.Decide(T(12, "<No Name>", [Src("Shop.Log.Pump()", "Log.cs", 30), F("System.Threading.Thread.StartCallback()")])));
        Assert.Equal(DebugThreadsKind.Other, DebugThreadsKinds.Decide(T(13, "", [])));
    }

    [Fact]
    public void AThreadWithoutANameIsTitledByItsId()
    {
        Assert.Equal("Thread 13", T(13, "", []).Title);
        Assert.Equal("Thread 14", T(14, "<No Name>", []).Title);
        Assert.Equal("Log writer", T(15, "Log writer", []).Title);
    }

    [Fact]
    public void KindsAreSaidInSentenceCase() =>
        Assert.Equal(["UI thread", "Main thread", "Pool worker", "Finalizer", "Timer", "Named", "Other"], Enum.GetValues<DebugThreadsKind>().Select(DebugThreadsKinds.Describe));

    [Fact]
    public void TheTopFrameIsTheTopOneWithSourceElseTheTopOne()
    {
        var blocked = DebugThreadsGrouping.Analyze(UiBlockedOnTask(), null);
        Assert.Equal("OrdersViewModel.Load · OrdersViewModel.cs:42", blocked.TopFrameText);
        var idle = DebugThreadsGrouping.Analyze(IdlePoolThread(4), null);
        Assert.Equal(0, idle.TopFrameIndex);
        Assert.Equal("[Native Frames]", idle.TopFrameText);
        Assert.Equal("No frames", DebugThreadsGrouping.Analyze(T(3, "", []), null).TopFrameText);
        Assert.Equal("Stack not read: timed out", DebugThreadsGrouping.Analyze(new DebugThreadsThread(3, "", [], Error: "timed out"), null).TopFrameText);
    }

    [Fact]
    public void SolutionCodeIsSourceInTheSolutionFolder()
    {
        Assert.True(DebugThreadsGrouping.Analyze(UiBlockedOnTask(), Root).HasSolutionCode);
        Assert.True(DebugThreadsGrouping.Analyze(UiBlockedOnTask(), Root.ToLowerInvariant() + @"\").HasSolutionCode);
        Assert.False(DebugThreadsGrouping.Analyze(UiBlockedOnTask(), @"C:\src\Sho").HasSolutionCode);
        Assert.False(DebugThreadsGrouping.Analyze(IdlePoolThread(4), Root).HasSolutionCode);
        Assert.True(DebugThreadsGrouping.Analyze(T(6, "", [new DebugThreadsFrame("Lib.Run()", @"D:\lib\Run.cs", 3)]), null).HasSolutionCode);
        Assert.False(DebugThreadsGrouping.Analyze(T(6, "", [new DebugThreadsFrame("Lib.Run()", @"D:\lib\Run.cs", 3)]), Root).HasSolutionCode);
    }
}
