using WpfStudio.Core.Debugging.DebugThreads;

namespace WpfStudio.Core.Tests.DebugThreads;

/// <summary>Stacks shaped like the ones the debugger reports for a WPF program, top frame first.</summary>
internal static class DebugThreadsStacks
{
    public const string Root = @"C:\src\Shop";

    public static DebugThreadsFrame F(string name) => new(name);
    public static DebugThreadsFrame Src(string name, string file, int line) => new(name, Root + @"\" + file, line);
    public static DebugThreadsThread T(int id, string name, params DebugThreadsFrame[] frames) => new(id, name, frames);
    public static DebugThreadsFrame[] Stack(params IEnumerable<DebugThreadsFrame>[] parts) => [.. parts.SelectMany(part => part)];

    /// <summary>The dispatcher's loop down to the program's Main.</summary>
    public static readonly DebugThreadsFrame[] MessageLoop =
    [
        F("System.Windows.Threading.Dispatcher.PushFrameImpl(System.Windows.Threading.DispatcherFrame frame)"),
        F("System.Windows.Threading.Dispatcher.PushFrame(System.Windows.Threading.DispatcherFrame frame)"),
        F("System.Windows.Threading.Dispatcher.Run()"),
        F("System.Windows.Application.RunDispatcher(object ignore)"),
        F("System.Windows.Application.RunInternal(System.Windows.Window window)"),
        F("System.Windows.Application.Run()"),
        Src("Shop.App.Main()", @"obj\Debug\App.g.cs", 51),
    ];

    /// <summary>The wait for the next message, above the loop.</summary>
    public static readonly DebugThreadsFrame[] GetMessage =
    [
        F("[Native Frames]"),
        F("MS.Win32.UnsafeNativeMethods.GetMessageW(ref System.Windows.Interop.MSG msg, System.Runtime.InteropServices.HandleRef hWnd, int uMsgFilterMin, int uMsgFilterMax)"),
        F("System.Windows.Threading.Dispatcher.GetMessage(ref System.Windows.Interop.MSG msg, nint hwnd, int minMessage, int maxMessage)"),
    ];

    /// <summary>A click routed from the loop to a handler, below the handler.</summary>
    public static readonly DebugThreadsFrame[] ClickRouting =
    [
        F("System.Windows.RoutedEventHandlerInfo.InvokeHandler(object target, System.Windows.RoutedEventArgs routedEventArgs)"),
        F("System.Windows.EventRoute.InvokeHandlersImpl(object source, System.Windows.RoutedEventArgs args, bool reRaised)"),
        F("System.Windows.UIElement.RaiseEventImpl(System.Windows.DependencyObject sender, System.Windows.RoutedEventArgs args)"),
        F("System.Windows.Controls.Primitives.ButtonBase.OnClick()"),
        F("System.Windows.Threading.ExceptionWrapper.InternalRealCall(System.Delegate callback, object args, int numArgs)"),
        F("System.Windows.Threading.ExceptionWrapper.TryCatchWhen(object source, System.Delegate callback, object args, int numArgs, System.Delegate catchHandler)"),
        F("System.Windows.Threading.Dispatcher.LegacyInvokeImpl(System.Windows.Threading.DispatcherPriority priority, System.TimeSpan timeout, System.Delegate method, object args, int numArgs)"),
        F("MS.Win32.HwndSubclass.SubclassWndProc(nint hwnd, int msg, nint wParam, nint lParam)"),
        F("[Native Frames]"),
    ];

    /// <summary>Task.Result blocking, from the top down to Task.get_Result.</summary>
    public static readonly DebugThreadsFrame[] TaskResultWait =
    [
        F("System.Threading.Monitor.Wait(object obj, int millisecondsTimeout)"),
        F("System.Threading.ManualResetEventSlim.Wait(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"),
        F("System.Threading.Tasks.Task.SpinThenBlockingWait(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"),
        F("System.Threading.Tasks.Task.InternalWaitCore(int millisecondsTimeout, System.Threading.CancellationToken cancellationToken)"),
        F("System.Threading.Tasks.Task<System.__Canon>.GetResultCore(bool waitCompletionNotification)"),
        F("System.Threading.Tasks.Task<System.__Canon>.get_Result()"),
    ];

    /// <summary>Dispatcher.Invoke from another thread, from the top down to Dispatcher.Invoke.</summary>
    public static readonly DebugThreadsFrame[] DispatcherInvokeWait =
    [
        F("System.Threading.WaitHandle.WaitOneNoCheck(int millisecondsTimeout, bool useTrueTimeout)"),
        F("System.Threading.WaitHandle.WaitOne(int millisecondsTimeout)"),
        F("System.Windows.Threading.DispatcherOperation.DispatcherOperationEvent.WaitOne()"),
        F("System.Windows.Threading.DispatcherOperation.Wait(System.TimeSpan timeout)"),
        F("System.Windows.Threading.Dispatcher.InvokeImpl(System.Windows.Threading.DispatcherOperation operation, System.Threading.CancellationToken cancellationToken, System.TimeSpan timeout)"),
        F("System.Windows.Threading.Dispatcher.Invoke(System.Action callback)"),
    ];

    /// <summary>A pool thread running one work item, below the item's own code.</summary>
    public static readonly DebugThreadsFrame[] PoolWorkItem =
    [
        F("System.Threading.Tasks.Task.InnerInvoke()"),
        F("System.Threading.ExecutionContext.RunFromThreadPoolDispatchLoop(System.Threading.Thread threadPoolThread, System.Threading.ExecutionContext executionContext, System.Threading.ContextCallback callback, object state)"),
        F("System.Threading.Tasks.Task.ExecuteWithThreadLocal(ref System.Threading.Tasks.Task currentTaskSlot, System.Threading.Thread threadPoolThread)"),
        F("System.Threading.ThreadPoolWorkQueue.Dispatch()"),
        F("System.Threading.PortableThreadPool.WorkerThread.WorkerDoWork(System.Threading.PortableThreadPool threadPoolInstance, ref bool spinWait)"),
        F("System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart()"),
        F("System.Threading.Thread.StartCallback()"),
    ];

    /// <summary>A pool thread with nothing to do.</summary>
    public static readonly DebugThreadsFrame[] IdlePool =
    [
        F("[Native Frames]"),
        F("System.Threading.LowLevelLifoSemaphore.WaitForSignal(int timeoutMs)"),
        F("System.Threading.LowLevelLifoSemaphore.Wait(int timeoutMs, bool spinWait)"),
        F("System.Threading.PortableThreadPool.WorkerThread.WorkerDoWork(System.Threading.PortableThreadPool threadPoolInstance, ref bool spinWait)"),
        F("System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart()"),
        F("System.Threading.Thread.StartCallback()"),
    ];

    public static DebugThreadsThread IdleUiThread(int id = 1) => T(id, "Main Thread", Stack(GetMessage, MessageLoop));

    /// <summary>The UI thread blocked in Task.Result inside OrdersViewModel.Load, called from a click.</summary>
    public static DebugThreadsThread UiBlockedOnTask(int id = 1) => T(id, "Main Thread", Stack(TaskResultWait,
        [Src("Shop.OrdersViewModel.Load()", "OrdersViewModel.cs", 42), Src("Shop.MainWindow.OnLoadClick(object sender, System.Windows.RoutedEventArgs e)", "MainWindow.xaml.cs", 18)],
        ClickRouting, MessageLoop));

    /// <summary>A pool thread in Dispatcher.Invoke from OrdersService.Report.</summary>
    public static DebugThreadsThread WaitsForUi(int id) => T(id, ".NET TP Worker", Stack(DispatcherInvokeWait,
        [Src("Shop.OrdersService.Report(int count)", "OrdersService.cs", 77), Src("Shop.OrdersService.<FetchAsync>d__4.MoveNext()", "OrdersService.cs", 31)],
        PoolWorkItem));

    public static DebugThreadsThread IdlePoolThread(int id) => T(id, ".NET TP Worker", IdlePool);

    public static DebugThreadsThread InLock(int id, string caller = "Shop.Cache.Get(string key)", int line = 12) => T(id, "", Stack(
        [F("System.Threading.Monitor.ReliableEnter(object obj, ref bool lockTaken)"), F("System.Threading.Monitor.Enter(object obj, ref bool lockTaken)"), Src(caller, "Cache.cs", line)],
        PoolWorkItem));
}
