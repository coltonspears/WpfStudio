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
        // A call the runtime makes for the program, to a COM object in another process: no managed frame says what the wait is.
        int save = Native(builder, Managed(builder, run, "Desk.Importer.Save()"), "clr.dll", "rpcrt4.dll", "ntdll.dll", "ntoskrnl.exe");
        for (int t = 0; t < 50; t++)
        {
            time.Ran(Worker);
            builder.AddSample(t, Worker, run, TraceThreadState.Running, 1);
        }
        time.SwitchedOut(Worker, 50, waiting: true, EtwThreadTime.DelayExecution);
        time.SwitchedIn(Worker, 150, sleep, true);
        time.SwitchedOut(Worker, 150, waiting: true, UserRequest);
        time.SwitchedIn(Worker, 210, save, true);
        time.SwitchedOut(Worker, 210, waiting: false, 0);
        time.SwitchedIn(Worker, 230, run, true);
        for (int t = 230; t < 250; t++) builder.AddSample(t, Worker, run, TraceThreadState.Running, 1);

        int draw = Native(builder, 0, "ntdll.dll", "kernel32.dll", "wpfgfx_v0400.dll", "d3d9.dll");
        int parked = Native(builder, 0, "ntdll.dll", "kernel32.dll", "wpfgfx_v0400.dll", "ntdll.dll", "ntoskrnl.exe");
        for (int t = 0; t < 20; t++)
        {
            time.Ran(Render);
            builder.AddSample(t, Render, draw, TraceThreadState.Native, 1);
        }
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
    public void AMethodThatBlocksInsideTheRuntimeIsWaitingForALock()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1, DurationMs = 400 };
        var time = new EtwThreadTime(builder);
        // The desktop runtime enters a lock in native code the compiler calls directly: no managed frame says so.
        int save = Native(builder, Managed(builder, 0, "Desk.Importer.Save()"), "clr.dll", "KernelBase.dll", "ntdll.dll", "ntoskrnl.exe");
        int load = Native(builder, Managed(builder, 0, "Desk.Importer.Load()"), "clr.dll", "ntdll.dll", "ntoskrnl.exe");
        time.Ran(1);
        // A wait the runtime reports: it has an event of its own, and is none of the waits returned below.
        time.Contending(1, true);
        time.SwitchedOut(1, 10, waiting: true, UserRequest);
        time.SwitchedIn(1, 90, save, true);
        time.Contending(1, false);
        // A wait it does not report. The lock went to another thread first, so the thread waited twice, losing its processor in between: one wait.
        time.SwitchedOut(1, 100, waiting: true, UserRequest);
        time.SwitchedIn(1, 130, load, true);
        time.SwitchedOut(1, 130.2, waiting: false, 0);
        time.SwitchedIn(1, 130.5, load, true);
        time.SwitchedOut(1, 130.6, waiting: true, UserRequest);
        time.SwitchedIn(1, 150, load, true);
        // The same place later is another wait.
        time.SwitchedOut(1, 200, waiting: true, UserRequest);
        time.SwitchedIn(1, 220, load, true);
        // The runtime suspended the thread to collect garbage: it waits inside the runtime in the middle of a method, and that is no lock.
        time.Paused(300, 340);
        time.SwitchedOut(1, 301, waiting: true, UserRequest);
        time.SwitchedIn(1, 341, load, true);
        // Neither is a wait Windows says is a sleep.
        time.SwitchedOut(1, 350, waiting: true, EtwThreadTime.DelayExecution);
        time.SwitchedIn(1, 360, load, true);
        // A lock entered through a method that says so is an unreported wait too, whenever it began.
        int tryEnter = Native(builder, Managed(builder, 0, "Desk.Importer.Load()", "System.Threading.Monitor.TryEnter(class System.Object,int32,bool&)"), "clr.dll", "ntoskrnl.exe");
        time.Paused(370, 390);
        time.SwitchedOut(1, 371, waiting: true, UserRequest);
        time.SwitchedIn(1, 386, tryEnter, true);
        int waited = builder.WaitStack(load);
        Assert.Equal("Desk.Importer.Load()", builder.FrameName(builder.Stacks.Frame(waited)));
        Assert.Equal(new[] { (1, 100d, 150d, waited, EtwThreadTime.LockWait.Shaped), (1, 200d, 220d, waited, EtwThreadTime.LockWait.Shaped), (1, 371d, 386d, builder.WaitStack(tryEnter), EtwThreadTime.LockWait.Named) }, time.Complete());
        var thread = Assert.Single(builder.Build().Threads);
        Assert.Equal((80 + 30 + 19 + 20 + 15, 40, 10), (Math.Round(thread.StateMs[(int)TraceThreadState.Lock]), Math.Round(thread.StateMs[(int)TraceThreadState.Waiting]), Math.Round(thread.StateMs[(int)TraceThreadState.Sleep])));
    }

    [Fact]
    public void AWaitThatAnEndingThreadWakesIsForThatThreadAndNotForALock()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1, DurationMs = 400 };
        var time = new EtwThreadTime(builder);
        // Thread.Join blocks inside the runtime with no managed frame of its own, as entering a lock does.
        int run = Native(builder, Managed(builder, 0, "Desk.Importer.Stop()"), "clr.dll", "KernelBase.dll", "ntdll.dll", "ntoskrnl.exe");
        int ui = Native(builder, Managed(builder, 0, "Desk.MainWindow.OnClosing()"), "clr.dll", "combase.dll", "user32.dll", "ntoskrnl.exe");
        time.Ran(1);
        time.Ran(4);
        // Stopping a worker: the first thread takes the lock the worker holds, to tell it to stop. The worker releases
        // the lock and goes on running, so a thread that is alive does the waking: that was a lock.
        time.SwitchedOut(1, 10, waiting: true, UserRequest);
        time.Readied(1, 2);
        time.SwitchedIn(1, 60.1, run, true);
        // At once it waits for the worker to end, in the same method. The worker says it is ending, and wakes those who wait for it as the last thing it does.
        time.SwitchedOut(1, 60.2, waiting: true, UserRequest);
        time.Ended(2);
        time.Readied(1, 2);
        time.SwitchedIn(1, 100.2, run, true);
        time.TakenDown(2);
        // A thread that serves messages while it waits for another to end waits in pieces. Only the last is ended by that thread.
        time.SwitchedOut(4, 110, waiting: true, EtwThreadTime.WrUserRequest);
        time.Readied(4, 9);
        time.SwitchedIn(4, 130, ui, true);
        time.SwitchedOut(4, 130.4, waiting: true, EtwThreadTime.WrUserRequest);
        time.Ended(5);
        time.Readied(4, 5);
        time.SwitchedIn(4, 170, ui, true);
        // The thread that ended gives up its processor for good, and Windows gives its id to another thread, of any
        // process: what that one wakes is not waiting for a thread to end.
        time.TakenDown(5);
        time.SwitchedOut(4, 200, waiting: true, EtwThreadTime.WrUserRequest);
        time.Readied(4, 5);
        time.SwitchedIn(4, 260, ui, true);
        Assert.Equal(new[] { (1, 10d, 60.1, builder.WaitStack(run), EtwThreadTime.LockWait.Shaped), (4, 200d, 260d, builder.WaitStack(ui), EtwThreadTime.LockWait.Shaped) }, time.Complete());
        var model = builder.Build();
        (double Lock, double Waiting) Of(int thread) => (Math.Round(model.Threads.Single(t => t.Id == thread).StateMs[(int)TraceThreadState.Lock]), Math.Round(model.Threads.Single(t => t.Id == thread).StateMs[(int)TraceThreadState.Waiting]));
        Assert.Equal((50, 40), Of(1));
        Assert.Equal((60, 60), Of(4));
    }

    [Fact]
    public void ASpanIsKnownByItsSpanIdOrByItsTextId()
    {
        // W3C ids: a span is its trace and span id, and names its parent by the same trace.
        Assert.Equal("dc5fc3fe2cdf60f5acbb8d2fe82437d8/4d9bb3e23244953e", TraceFileReader.SpanKey("dc5fc3fe2cdf60f5acbb8d2fe82437d8", "4d9bb3e23244953e", "00-dc5fc3fe2cdf60f5acbb8d2fe82437d8-4d9bb3e23244953e-00"));
        Assert.Null(TraceFileReader.SpanKey("dc5fc3fe2cdf60f5acbb8d2fe82437d8", "0000000000000000", null));
        Assert.Null(TraceFileReader.SpanKey("dc5fc3fe2cdf60f5acbb8d2fe82437d8", "0000000000000000", ""));
        // What .NET Framework gives an activity by default: no W3C ids, and a text id. A span under it has W3C ids of
        // its own and no parent span id, and names its parent by the parent's text id.
        string root = TraceFileReader.SpanKey("00000000000000000000000000000000", "0000000000000000", "|7f2a4c1e.1.")!;
        Assert.Equal("|7f2a4c1e.1.", root);
        Assert.Equal(root, TraceFileReader.SpanKey("dc5fc3fe2cdf60f5acbb8d2fe82437d8", "0000000000000000", "|7f2a4c1e.1."));
        // A recording made before the text ids were asked for has neither.
        Assert.Null(TraceFileReader.SpanKey("00000000000000000000000000000000", "0000000000000000", null));
        Assert.Null(TraceFileReader.SpanKey(null, null, null));
    }

    [Fact]
    public void WhatBlocksInsideTheRuntimeForAnotherReasonIsNotTakenForALock()
    {
        var builder = new TraceModelBuilder();
        int click = Managed(builder, 0, "Desk.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)");
        Assert.True(builder.BlocksInRuntime(Native(builder, click, "clr.dll", "KernelBase.dll", "ntdll.dll", "ntoskrnl.exe")));
        // A synchronized method of the framework is entered the same way.
        Assert.True(builder.BlocksInRuntime(Native(builder, Managed(builder, click, "System.IO.TextWriter+SyncTextWriter.WriteLine(class System.String)"), "clr.dll", "ntoskrnl.exe")));
        // A native function the program called through a stub waits for itself.
        Assert.False(builder.BlocksInRuntime(Native(builder, Managed(builder, click, "DomainBoundILStubClass.IL_STUB_PInvoke(int)"), "kernel32.dll", "ntoskrnl.exe")));
        // A call to a COM object passes through the runtime and then leaves it.
        Assert.False(builder.BlocksInRuntime(Native(builder, click, "clr.dll", "combase.dll", "rpcrt4.dll", "ntdll.dll", "ntoskrnl.exe")));
        // The runtime's services under a managed name block for reasons of their own: starting a thread, waiting for finalizers.
        Assert.False(builder.BlocksInRuntime(Native(builder, Managed(builder, click, "System.Threading.Thread.Start()"), "clr.dll", "ntoskrnl.exe")));
        Assert.False(builder.BlocksInRuntime(Native(builder, Managed(builder, click, "System.GC.WaitForPendingFinalizers()"), "clr.dll", "ntoskrnl.exe")));
        Assert.False(builder.BlocksInRuntime(Native(builder, 0, "ntdll.dll", "clr.dll", "ntoskrnl.exe")));
        Assert.False(builder.BlocksInRuntime(click));
    }

    [Fact]
    public void AWaitThatASynchronizationContextCarriesOutIsNamedByTheCodeThatWaits()
    {
        var builder = new TraceModelBuilder { Measured = true, SampleIntervalMs = 1, DurationMs = 400 };
        var time = new EtwThreadTime(builder);
        string[] relay = ["System.Threading.SynchronizationContext.InvokeWaitMethodHelper(class System.Threading.SynchronizationContext,native int[],bool,int32)", "System.Windows.Threading.DispatcherSynchronizationContext.Wait(native int[],bool,int32)"];
        string[] pumping = ["clr.dll", "combase.dll", "user32.dll", "win32u.dll", "ntoskrnl.exe"];
        int click = Managed(builder, Managed(builder, 0, Loop), "Desk.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)");
        // A dispatcher's context asks to be told of waits. The runtime then has the context do the waiting, which keeps
        // the window's messages served meanwhile: Windows sees a thread waiting for a message, as an idle one does.
        int result = Managed(builder, click, "System.Threading.Tasks.Task.Wait()", "System.Threading.Tasks.Task.InternalWait(int32,value class System.Threading.CancellationToken)",
            "System.Threading.Tasks.Task.SpinThenBlockingWait(int32,value class System.Threading.CancellationToken)", "System.Threading.ManualResetEventSlim.Wait(int32,value class System.Threading.CancellationToken)");
        int onTask = Native(builder, Managed(builder, Native(builder, result, "clr.dll"), relay), pumping);
        int onLock = Native(builder, Managed(builder, Native(builder, click, "clr.dll"), relay), pumping);
        // With its message processing switched off, the dispatcher waits through a native function instead.
        int unpumped = Native(builder, Managed(builder, Native(builder, click, "clr.dll"), [.. relay, "DomainBoundILStubClass.IL_STUB_PInvoke(int32,native int[],bool,int32,bool)"]), "KernelBase.dll", "ntdll.dll", "ntoskrnl.exe");
        Assert.Equal(TraceThreadState.BlockedOnTask, builder.WaitKind(onTask));
        Assert.Null(builder.WaitKind(onLock));
        Assert.True(builder.BlocksInRuntime(onLock));
        Assert.True(builder.BlocksInRuntime(unpumped));
        // The time is the method's that waits: how the wait was carried out is not part of its stack.
        Assert.Equal(result, builder.WaitStack(onTask));
        Assert.Equal(click, builder.WaitStack(onLock));
        Assert.Equal(click, builder.WaitStack(unpumped));

        time.Ran(Ui);
        time.SwitchedOut(Ui, 10, waiting: true, EtwThreadTime.WrUserRequest);
        time.SwitchedIn(Ui, 110, onTask, true);
        time.SwitchedOut(Ui, 120, waiting: true, EtwThreadTime.WrUserRequest);
        time.SwitchedIn(Ui, 180, onLock, true);
        Assert.Equal(new[] { (Ui, 120d, 180d, click, EtwThreadTime.LockWait.Shaped) }, time.Complete());
        var thread = Assert.Single(builder.Build().Threads);
        Assert.Equal((100, 60, 0), (Math.Round(thread.StateMs[(int)TraceThreadState.BlockedOnTask]), Math.Round(thread.StateMs[(int)TraceThreadState.Lock]), Math.Round(thread.StateMs[(int)TraceThreadState.Idle])));

        // A recording of modern .NET has the managed frames only, with the method that makes the operating system's call innermost.
        var modern = new TraceModelBuilder();
        string[] blocked = ["Desk.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)", "System.Threading.Tasks.Task.Wait()", "System.Threading.Tasks.Task.InternalWait(int32,value class System.Threading.CancellationToken)",
            "System.Threading.Tasks.Task.SpinThenBlockingWait(int32,value class System.Threading.CancellationToken)", "System.Threading.ManualResetEventSlim.Wait(int32,value class System.Threading.CancellationToken)", "System.Threading.Monitor.Wait(class System.Object,int32)"];
        string[] carried = ["System.Threading.SynchronizationContext.InvokeWaitMethodHelper(class System.Threading.SynchronizationContext,native int[],bool,int32)", "System.Windows.Threading.DispatcherSynchronizationContext.Wait(native int[],bool,int32)",
            "System.Threading.SynchronizationContext.WaitHelper(native int[],bool,int32)", "System.Threading.WaitHandle.WaitMultipleIgnoringSyncContext(value class System.ReadOnlySpan`1<native int>,bool,int32)"];
        Assert.Equal(TraceThreadState.BlockedOnTask, modern.WaitKind(modern.Stack("Desk", [.. blocked, .. carried])));
        Assert.Equal(TraceThreadState.Lock, modern.WaitKind(modern.Stack("Desk", [blocked[0], "System.Threading.Monitor.ReliableEnter(class System.Object,bool&)", .. carried])));
    }

    [Theory]
    [InlineData("4.8.4718.0", "V 4.0.30319.0", ".NET Framework 4.8 (4.8.4718.0)")]
    [InlineData("4.8.9232.0 built by: NET481REL1LAST_C", "V 4.0.30319.0", ".NET Framework 4.8 (4.8.9232.0)")]
    [InlineData("4.7.3062.0", "", ".NET Framework 4.7 (4.7.3062.0)")]
    // Every release from 4.0 to 4.5.2 carries the same number.
    [InlineData("4.0.30319.34209", "V 4.0.30319.0", ".NET Framework 4")]
    [InlineData(null, "V 4.0.30319.0", ".NET Framework 4")]
    [InlineData("", "v2.0.50727", ".NET Framework 2.0 to 3.5")]
    [InlineData(null, "", ".NET Framework")]
    public void TheDesktopRuntimeIsNamedByTheReleaseItsFileCarries(string? fileVersion, string runtimeVersion, string expected) =>
        Assert.Equal(expected, TraceFileReader.DesktopRuntimeName(fileVersion, runtimeVersion));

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
