using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling.Tracing;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>
/// What a recording made with Windows event tracing (a .NET Framework process) adds to the model: samples that are
/// measured, waits that come from context switches, and native frames. Built by hand, so it runs on any system.
/// </summary>
public sealed class EventTraceModelTests
{
    private const int Ui = 10, Worker = 20, Render = 30;
    private const int UserRequest = 6;
    private static readonly string[] Loop = ["Desk.App.Main()", "System.Windows.Application.Run()", "System.Windows.Threading.Dispatcher.PushFrameImpl(class System.Windows.Threading.DispatcherFrame)"];
    private static readonly string[] Start = ["System.Threading.ThreadHelper.ThreadStart()", "System.Threading.ExecutionContext.Run(class System.Threading.ExecutionContext,class System.Threading.ContextCallback,class System.Object)", "System.Threading.ThreadHelper.ThreadStart_Context(class System.Object)"];

    private static int Native(TraceModelBuilder builder, int node, params string[] modules)
    {
        foreach (string module in modules) node = builder.Push(node, builder.NativeFrame(module));
        return node;
    }

    private static int Managed(TraceModelBuilder builder, int node, params string[] frames)
    {
        foreach (string frame in frames) node = builder.Push(node, builder.Frame(frame, frame.StartsWith("Desk.", StringComparison.Ordinal) ? "Desk" : "mscorlib"));
        return node;
    }

    /// <summary>
    /// UI thread: at its message loop until 100, busy in OnClick until 400 (50 ms of it inside the runtime), at its loop until 500.
    /// Worker: runs 50 ms, sleeps 100, waits 60 for something no frame names, is preempted for 20, runs 20.
    /// Render thread: native only, busy 20 ms and then waiting.
    /// </summary>
    private static TraceAnalysis Desk()
    {
        var builder = new TraceModelBuilder { ProcessName = "Desk", ProcessId = 77, Runtime = ".NET Framework", ProcessorCount = 4, DurationMs = 500, Measured = true, SampleIntervalMs = 1 };
        var time = new EtwThreadTime(builder);
        // Every stack starts as Windows hands it over: the operating system and the runtime, then managed code.
        int boot = Native(builder, 0, "ntdll.dll", "kernel32.dll", "mscoree.dll", "clr.dll");
        int loop = Managed(builder, boot, Loop);
        int pump = Native(builder, Managed(builder, loop, "System.Windows.Threading.Dispatcher.GetMessage(value class MSG&,int,int32,int32)", "MS.Win32.UnsafeNativeMethods.GetMessageW(value class MSG&,value class HandleRef,int32,int32)",
            "DomainBoundILStubClass.IL_STUB_PInvoke(value class MSG&,value class HandleRef,int32,int32)"), "user32.dll", "win32u.dll", "ntoskrnl.exe");
        int click = Managed(builder, loop, "Desk.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)", "Desk.Orders.Load(int32)");
        int inRuntime = Native(builder, click, "clr.dll", "clr.dll", "ntdll.dll");
        time.SwitchedIn(Ui, 100, pump, builder.HasManagedFrame(pump));
        for (int t = 100; t < 400; t++)
        {
            time.Ran(Ui);
            builder.AddSample(t, Ui, t < 350 ? click : inRuntime, t < 350 ? TraceThreadState.Running : TraceThreadState.Native, 1);
        }
        time.SwitchedOut(Ui, 400, waiting: true, EtwThreadTime.WrUserRequest);
        time.SwitchedIn(Ui, 500, pump, true);

        int run = Managed(builder, Native(builder, 0, "ntdll.dll", "kernel32.dll", "clr.dll"), [.. Start, "Desk.Importer.Run()"]);
        int sleep = Native(builder, Managed(builder, run, "System.Threading.Thread.Sleep(int32)"), "clr.dll", "KernelBase.dll", "ntdll.dll", "ntoskrnl.exe");
        // The lock call was inlined, so no managed frame says what the wait is.
        int save = Native(builder, Managed(builder, run, "Desk.Importer.Save()"), "clr.dll", "ntdll.dll", "ntoskrnl.exe");
        for (int t = 0; t < 50; t++) { time.Ran(Worker); builder.AddSample(t, Worker, run, TraceThreadState.Running, 1); }
        time.SwitchedOut(Worker, 50, waiting: true, EtwThreadTime.DelayExecution);
        time.SwitchedIn(Worker, 150, sleep, true);
        time.SwitchedOut(Worker, 150, waiting: true, UserRequest);
        time.SwitchedIn(Worker, 210, save, true);
        time.SwitchedOut(Worker, 210, waiting: false, 0);
        time.SwitchedIn(Worker, 230, run, true);
        for (int t = 230; t < 250; t++) builder.AddSample(t, Worker, run, TraceThreadState.Running, 1);

        int draw = Native(builder, 0, "ntdll.dll", "kernel32.dll", "wpfgfx_v0400.dll", "d3d9.dll");
        int parked = Native(builder, 0, "ntdll.dll", "kernel32.dll", "wpfgfx_v0400.dll", "ntdll.dll", "ntoskrnl.exe");
        for (int t = 0; t < 20; t++) { time.Ran(Render); builder.AddSample(t, Render, draw, TraceThreadState.Native, 1); }
        time.SwitchedOut(Render, 20, waiting: true, UserRequest);
        time.SwitchedIn(Render, 300, parked, false);
        time.Complete();
        return new(builder.Build(), "desk");
    }

    [Fact]
    public void NativeFramesFoldByModuleAndTheStartOfAThreadIsDropped()
    {
        var builder = new TraceModelBuilder();
        int boot = Native(builder, 0, "ntdll.dll", "ntdll.dll", "kernel32.dll", "clr.dll", "clr.dll");
        Assert.Equal(3, builder.Stacks.Depth(boot));
        Assert.False(builder.HasManagedFrame(boot));
        int main = Managed(builder, boot, "Desk.App.Main()");
        // The managed entry point is the root of the stack: what started the thread is not part of it.
        Assert.Equal(1, builder.Stacks.Depth(main));
        Assert.True(builder.HasManagedFrame(main));
        int inside = Native(builder, main, "clr.dll", "clr.dll", "ntdll.dll", "clr.dll");
        Assert.Equal(4, builder.Stacks.Depth(inside));
        Assert.True(builder.HasManagedFrame(inside));
        Assert.Equal("[native code in clr.dll]", builder.FrameName(builder.Stacks.Frame(inside)));
        // The same path interns to the same stack, whichever sample walks it.
        Assert.Equal(inside, Native(builder, Managed(builder, Native(builder, 0, "ntdll.dll"), "Desk.App.Main()"), "clr.dll", "ntdll.dll", "clr.dll"));
    }

    [Fact]
    public void ThreadsGetTheirTimeFromProcessorSamplesAndContextSwitches()
    {
        var summary = Desk().GetSummary(default);
        Assert.Equal(1, summary.SampleIntervalMs);
        var ui = Assert.Single(summary.Threads, t => t.ThreadId == Ui);
        Assert.Equal(("Main thread (UI)", "UI"), (ui.Name, ui.Kind));
        Assert.Equal((250, 50, 200), (Math.Round(ui.RunningMs), Math.Round(ui.NativeMs), Math.Round(ui.IdleMs)));
        var worker = Assert.Single(summary.Threads, t => t.ThreadId == Worker);
        Assert.Equal("Thread: Importer.Run", worker.Name);
        // 50 ms and 20 ms on a processor, and the 20 ms it was kept off one while it wanted to run.
        Assert.Equal((90, 160), (Math.Round(worker.RunningMs), Math.Round(worker.BlockedMs)));
        var render = Assert.Single(summary.Threads, t => t.ThreadId == Render);
        Assert.Equal("Native thread 1 (wpfgfx_v0400)", render.Name);
        Assert.Equal((20, 280), (Math.Round(render.NativeMs), Math.Round(render.IdleMs)));
        Assert.Contains(summary.Limits, limit => limit.StartsWith("Windows recorded this trace", StringComparison.Ordinal));
        Assert.DoesNotContain(summary.Limits, limit => limit.Contains("Only threads that run managed code", StringComparison.Ordinal));
    }

    [Fact]
    public void AWaitIsNamedByItsManagedFramesAndOtherwiseByWhatWindowsSays()
    {
        var analysis = Desk();
        double Ms(TraceStates states) => analysis.GetCallTree(new("desk", new(ThreadIds: [Worker], States: states)), default).Total;
        Assert.Equal(100, Math.Round(Ms(TraceStates.Sleep)));
        Assert.Equal(60, Math.Round(Ms(TraceStates.Waiting)));
        Assert.Equal(90, Math.Round(Ms(TraceStates.Running)));
        // A wait is cut into samples, so a time range takes the part of it that is inside the range.
        Assert.Equal(40, Math.Round(analysis.GetCallTree(new("desk", new(StartMs: 60, EndMs: 100, ThreadIds: [Worker], States: TraceStates.Sleep)), default).Total));
        // The time is the method's that waits, not the runtime's and the kernel's under it.
        var sleep = analysis.GetHotSpots(new("desk", new(ThreadIds: [Worker], States: TraceStates.Sleep), Take: 1), default).Items[0];
        Assert.StartsWith("System.Threading.Thread.Sleep", sleep.Method, StringComparison.Ordinal);
        Assert.Equal(100, Math.Round(sleep.Self));
        Assert.Equal(60, Math.Round(analysis.GetHotSpots(new("desk", new(ThreadIds: [Worker], States: TraceStates.Waiting), Take: 1), default).Items[0].Self));
    }

    [Fact]
    public void AWaitInNativeCodeTheProgramCalledKeepsTheModuleItCalled()
    {
        var builder = new TraceModelBuilder();
        int call = Managed(builder, 0, "Desk.Scanner.Read()", "DomainBoundILStubClass.IL_STUB_PInvoke(int)");
        int inDriver = Native(builder, call, "twain_32.dll", "ntdll.dll", "ntoskrnl.exe");
        int kept = builder.WaitStack(inDriver);
        Assert.Equal("[native code in twain_32.dll]", builder.FrameName(builder.Stacks.Frame(kept)));
        Assert.Equal(call, builder.Stacks.Parent(kept));
        int wait = Managed(builder, 0, "Desk.Scanner.Read()", "System.Threading.Monitor.Wait(class System.Object,int32,bool)");
        Assert.Equal(wait, builder.WaitStack(Native(builder, wait, "clr.dll", "KernelBase.dll", "ntoskrnl.exe")));
        // A thread with no managed frame has nothing but its modules to show.
        int native = Native(builder, 0, "ntdll.dll", "wpfgfx_v0400.dll", "ntoskrnl.exe");
        Assert.Equal(native, builder.WaitStack(native));
    }

    [Fact]
    public void AWaitTheRuntimeReportsAsContentionIsALockWait()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1, DurationMs = 400 };
        var time = new EtwThreadTime(builder);
        // The runtime enters a lock in its own native code: the stack of a lock wait has no frame that says so.
        int save = Native(builder, Managed(builder, 0, "Desk.Importer.Save()"), "clr.dll", "ntoskrnl.exe");
        int load = Native(builder, Managed(builder, 0, "Desk.Importer.Load()"), "clr.dll", "ntoskrnl.exe");
        time.Ran(1);
        // Announced: the runtime says when the wait for the lock starts and when it ends.
        time.Contending(1);
        time.SwitchedOut(1, 10, waiting: true, UserRequest);
        time.SwitchedIn(1, 90, save, true);
        Assert.Null(time.Contended(1, 90.1));
        // Not announced, which is what the desktop runtime does for a lock nobody waited for before: only the end is reported.
        // The lock went to another thread first, so the thread waited twice, and lost its processor in between.
        time.SwitchedOut(1, 100, waiting: true, UserRequest);
        time.SwitchedIn(1, 130, load, true);
        time.SwitchedOut(1, 131, waiting: false, 0);
        time.SwitchedIn(1, 132, load, true);
        time.SwitchedOut(1, 133, waiting: true, UserRequest);
        time.SwitchedIn(1, 150, load, true);
        Assert.Equal((100, 150, builder.WaitStack(load)), time.Contended(1, 150.2));
        // A wait that ended long before the report, or at another place than the wait just before the report, was for something else.
        time.SwitchedOut(1, 160, waiting: true, UserRequest);
        time.SwitchedIn(1, 200, load, true);
        Assert.Null(time.Contended(1, 260));
        time.SwitchedOut(1, 300, waiting: true, UserRequest);
        time.SwitchedIn(1, 320, save, true);
        time.SwitchedOut(1, 330, waiting: true, UserRequest);
        time.SwitchedIn(1, 335, load, true);
        Assert.Equal((330, 335, builder.WaitStack(load)), time.Contended(1, 335));
        time.Complete();
        var thread = Assert.Single(builder.Build().Threads);
        Assert.Equal((80 + 30 + 17 + 5, 40 + 20, 1), (Math.Round(thread.StateMs[(int)TraceThreadState.Lock]), Math.Round(thread.StateMs[(int)TraceThreadState.Waiting]), Math.Round(thread.StateMs[(int)TraceThreadState.Running])));
    }

    [Fact]
    public void AModuleIsSpelledAsTheRuntimeReportsItsFile()
    {
        var builder = new TraceModelBuilder();
        // Windows named these files first, and the trace library keeps what Windows says in lower case.
        int main = builder.Frame("Desk.App.Main()", "desk.app", @"c:\apps\desk\desk.app.exe");
        int concat = builder.Frame("System.String.Concat(class System.String,class System.String)", "mscorlib", @"c:\windows\assembly\nativeimages_v4.0.30319_64\mscorlib\abc\mscorlib.ni.dll");
        int native = builder.NativeFrame("clr.dll", @"c:\windows\microsoft.net\framework64\v4.0.30319\clr.dll");
        builder.SpellModules(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Apps\Desk\Desk.App.exe"] = @"C:\Apps\Desk\Desk.App.exe",
            [@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\clr.dll"] = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\clr.dll",
        });
        var frames = builder.Build().Frames;
        Assert.Equal(("Desk.App", @"C:\Apps\Desk\Desk.App.exe", true), (frames[main].Module, frames[main].ModulePath, frames[main].IsUserCode));
        Assert.Equal("mscorlib", frames[concat].Module);
        Assert.Equal("clr", frames[native].Module);
        Assert.StartsWith(@"c:\windows", frames[native].ModulePath, StringComparison.Ordinal);
    }

    [Fact]
    public void ThreadsThatRunNoManagedCodeAreNamedByWhatWindowsKnowsOfThem()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1 };
        int waiting = Native(builder, 0, "ntdll.dll", "ntoskrnl.exe");
        int runtime = Native(builder, 0, "ntdll.dll", "kernel32.dll", "clr.dll", "KernelBase.dll", "ntoskrnl.exe");
        int tick = Managed(builder, Native(builder, 0, "ntdll.dll", "clr.dll"), "System.Threading.TimerQueue.AppDomainTimerCallback(int32)", "System.Threading.TimerQueue.FireNextTimers()", "Desk.Clock.Tick(class System.Object)");
        builder.AddSample(0, 1, waiting, TraceThreadState.Idle, 5);
        builder.AddSample(1, 2, runtime, TraceThreadState.Idle, 5);
        builder.NameThread(2, ".NET Finalizer Thread");
        builder.AddSample(2, 3, tick, TraceThreadState.Running, 1);
        builder.AddSample(3, 4, waiting, TraceThreadState.Idle, 5);
        builder.AddSample(9, 4, runtime, TraceThreadState.Native, 1);
        builder.AddSample(4, 5, runtime, TraceThreadState.Idle, 5);
        builder.NameThread(5, "importer");
        var threads = builder.Build().Threads.ToDictionary(t => t.Id, t => (t.Kind, t.Name));
        // The operating system's own pool thread: nothing but the system's modules, so nothing to name it by.
        Assert.Equal(("Thread", "Native thread 1"), threads[1]);
        Assert.Equal(("Runtime", "Runtime: Finalizer"), threads[2]);
        // The desktop runtime fires timers on a pool thread.
        Assert.Equal(("Pool", "Pool worker 1"), threads[3]);
        Assert.Equal(("Thread", "Native thread 2 (clr)"), threads[4]);
        Assert.Equal(("Thread", "Thread: importer"), threads[5]);
    }

    [Fact]
    public void TheUiThreadIsBusyWhileItHasAProcessorAndIdleAtItsMessageLoop()
    {
        var analysis = Desk();
        var freeze = Assert.Single(analysis.GetEvents(new("desk", TraceEventKind.UiFreeze), default).Items);
        Assert.Equal((100, 300), (Math.Round(freeze.TimeMs), Math.Round(freeze.DurationMs)));
        Assert.Contains("Desk.Orders.Load", freeze.Detail, StringComparison.Ordinal);
        // Native code on a processor is processor time: the CPU graph counts it.
        var timeline = analysis.GetTimeline(new("desk", 0, 500, 50), default);
        Assert.Equal(1, Math.Round(timeline.Cpu[36], 2));
        Assert.Equal(0, Math.Round(timeline.Cpu[45], 2));
    }

    [Fact]
    public void AThreadSeenFirstWhenItResumesWasWaitingThereSinceItStarted()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1, DurationMs = 400 };
        var time = new EtwThreadTime(builder);
        int wait = Native(builder, Managed(builder, 0, "Desk.Queue.Take()", "System.Threading.Monitor.Wait(class System.Object,int32)"), "clr.dll", "ntoskrnl.exe");
        time.SwitchedIn(1, 120, wait, true);
        time.Started(2, 200);
        time.SwitchedIn(2, 260, wait, true);
        // A processor sample first: the thread was running, so its first switch in ends no wait.
        time.Ran(3);
        time.SwitchedIn(3, 90, wait, true);
        time.SwitchedOut(3, 100, waiting: true, UserRequest);
        // The thread says it is ending. Windows still schedules it while it is taken down, which is no wait of the program's.
        time.Ended(3);
        time.SwitchedIn(3, 300, wait, true);
        time.SwitchedOut(3, 301, waiting: true, UserRequest);
        // Its id then goes to a thread that starts later, and waits from its own start.
        time.Started(3, 320);
        time.SwitchedIn(3, 350, wait, true);
        time.Complete();
        var model = builder.Build();
        double Total(int thread) => model.Threads.Single(t => t.Id == thread).StateMs[(int)TraceThreadState.Waiting];
        Assert.Equal(120, Math.Round(Total(1)));
        Assert.Equal(60, Math.Round(Total(2)));
        Assert.Equal(30, Math.Round(Total(3)));
        Assert.All(model.SampleWeight, weight => Assert.InRange(weight, 0.0001f, (float)EtwThreadTime.MaxSliceMs));
    }

    [Theory]
    [InlineData("System.Threading.ThreadHelper.ThreadStart_Context(class System.Object)", true)]
    [InlineData("System.Threading.ExecutionContext.RunInternal(class System.Threading.ExecutionContext,class System.Threading.ContextCallback,class System.Object,bool)", true)]
    [InlineData("Desk.Importer.Run()", false)]
    public void TheDesktopRuntimesThreadStartIsNotWhatAThreadRuns(string raw, bool expected) => Assert.Equal(expected, FrameNames.IsThreadStart(FrameNames.Key(raw)));

    [Theory]
    [InlineData("System.IO.__ConsoleStream.ReadFileNative(class Microsoft.Win32.SafeHandles.SafeFileHandle,unsigned int8[],int32,int32,bool,bool,int32&)", "Io")]
    [InlineData("System.IO.FileStream.ReadFileNative(class Microsoft.Win32.SafeHandles.SafeFileHandle,unsigned int8[],int32,int32,value class System.Threading.NativeOverlapped*,int32&)", "Io")]
    [InlineData("System.Threading.WaitHandle.InternalWaitOne(class System.Runtime.InteropServices.SafeHandle,int64,bool,bool)", "Wait")]
    [InlineData("System.Threading.Monitor.ReliableEnter(class System.Object,bool&)", "LockEnter")]
    [InlineData("DomainBoundILStubClass.IL_STUB_PInvoke(int)", "Stub")]
    public void DesktopRuntimeFramesThatExplainAWaitAreRecognized(string raw, string expected) => Assert.Equal(expected, FrameNames.Role(FrameNames.Key(raw)).ToString());
}
