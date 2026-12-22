using System.Text;

namespace WpfStudio.Profiling.Tracing;

/// <summary>What a frame means for the state of a thread sampled outside managed code.</summary>
internal enum FrameRole : byte
{
    None,
    /// <summary>A marshalling stub; the frame below it is the one that matters.</summary>
    Stub,
    Sleep,
    LockEnter,
    /// <summary>A blocking primitive: who called it decides what the wait means.</summary>
    Wait,
    TaskWait,
    /// <summary>A loop that parks its thread when there is nothing to do.</summary>
    IdleOwner,
    MessagePump,
    Io,
    /// <summary>Code of a native module, in a recording that has native frames. Like a stub, the frame below it matters.</summary>
    Native,
    /// <summary>
    /// A synchronization context carrying out a wait for the runtime. A context that asks to be told of waits, as a WPF
    /// dispatcher's does, is called by the runtime to do the waiting, whatever the wait is for: a lock, a task, a
    /// handle. Its frames then sit between the wait and the code that waits, and the frames below them matter.
    /// </summary>
    WaitRelay,
}

[Flags]
internal enum ThreadMarkers : byte
{
    None = 0,
    UiLoop = 1,
    PoolWorker = 2,
    Timer = 4,
    Runtime = 8,
    Main = 16,
}

/// <summary>
/// Turns the runtime's method names (IL type names, compiler-generated state machines and closures) into the names a
/// developer wrote, and recognizes the framework frames that say what a thread is waiting for.
/// </summary>
internal static class FrameNames
{
    private static readonly (string Il, string CSharp)[] Primitives =
    [
        ("unsigned int8", "byte"), ("unsigned int16", "ushort"), ("unsigned int32", "uint"), ("unsigned int64", "ulong"), ("unsigned int", "nuint"),
        ("int8", "sbyte"), ("int16", "short"), ("int32", "int"), ("int64", "long"), ("float32", "float"), ("float64", "double"),
        ("wchar", "char"), ("typedbyref", "TypedReference"),
        ("System.String", "string"), ("System.Object", "object"), ("System.Int32", "int"), ("System.Int64", "long"), ("System.Boolean", "bool"),
        ("System.Double", "double"), ("System.Single", "float"), ("System.Byte", "byte"), ("System.Char", "char"), ("System.Void", "void"),
        ("System.UInt32", "uint"), ("System.UInt64", "ulong"), ("System.Int16", "short"), ("System.UInt16", "ushort"), ("System.Decimal", "decimal"),
        ("System.__Canon", "T"),
    ];

    private static readonly string[] Sleeps = ["System.Threading.Thread.Sleep", "System.Threading.Thread.UninterruptibleSleep", "System.Threading.Thread.SpinWait", "System.Threading.SpinWait.SpinOnce"];

    private static readonly string[] Locks =
    [
        "System.Threading.Monitor.Enter", "System.Threading.Monitor.TryEnter", "System.Threading.Monitor.ReliableEnter", "System.Threading.Lock.Enter",
        "System.Threading.Lock.TryEnter", "System.Threading.ReaderWriterLockSlim.Enter", "System.Threading.ReaderWriterLockSlim.TryEnter",
        "System.Threading.ReaderWriterLockSlim.WaitOnEvent", "System.Threading.SpinLock.", "System.Threading.ReaderWriterLock.Acquire",
        "System.Threading.ReaderWriterLock.UpgradeToWriterLock",
    ];

    private static readonly string[] Waits =
    [
        "System.Threading.Monitor.Wait", "System.Threading.Monitor.ObjWait", "System.Threading.WaitHandle.", "System.Threading.ManualResetEventSlim.Wait",
        "System.Threading.SemaphoreSlim.Wait", "System.Threading.LowLevelLifoSemaphore.", "System.Threading.LowLevelMonitor.", "System.Threading.LowLevelLock.",
        "System.Threading.CountdownEvent.Wait", "System.Threading.Barrier.SignalAndWait", "System.Threading.WaitSubsystem", "System.Threading.Thread.Join",
        "System.Threading.Condition.Wait", "Interop+Kernel32.WaitForSingleObject", "Interop+Kernel32.WaitForMultipleObjects", "Interop+Kernel32.SleepEx",
    ];

    private static readonly string[] TaskWaits =
    [
        "System.Threading.Tasks.Task.SpinThenBlockingWait", "System.Threading.Tasks.Task.InternalWait", "System.Threading.Tasks.Task.Wait",
        "System.Threading.Tasks.Task`1.get_Result", "System.Threading.Tasks.Task`1.GetResultCore", "System.Threading.Tasks.ValueTask`1.get_Result",
        "System.Runtime.CompilerServices.TaskAwaiter.HandleNonSuccessAndDebuggerNotification", "System.Runtime.CompilerServices.TaskAwaiter.GetResult",
        "System.Runtime.CompilerServices.TaskAwaiter`1.GetResult", "System.Runtime.CompilerServices.ConfiguredTaskAwaitable",
    ];

    private static readonly string[] IdleOwners =
    [
        "System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart", "System.Threading.PortableThreadPool+GateThread.GateThreadStart",
        "System.Threading.PortableThreadPool+WaitThread.WaitThreadStart", "System.Threading.PortableThreadPool+IOCompletionPoller.Poll",
        "System.Threading.TimerQueue.TimerThread", "System.Diagnostics.Tracing.CounterGroup.PollForValues", "System.Net.Sockets.SocketAsyncEngine.EventLoop",
        "System.Diagnostics.Tracing.EventPipeEventDispatcher.DispatchEventsToEventListeners",
    ];

    private static readonly string[] Ios =
    [
        "Interop+Sys.Read", "Interop+Sys.Write", "Interop+Sys.PRead", "Interop+Sys.PWrite", "Interop+Sys.Poll", "Interop+Sys.Select", "Interop+Sys.Receive",
        "Interop+Sys.Send", "Interop+Sys.Accept", "Interop+Sys.Connect", "Interop+Sys.FSync", "Interop+Sys.Open", "Interop+Kernel32.ReadFile",
        "Interop+Kernel32.WriteFile", "Interop+Kernel32.FlushFileBuffers", "Interop+Kernel32.CreateFile", "Interop+Kernel32.GetQueuedCompletionStatus",
        "Interop+Kernel32.ConnectNamedPipe", "Interop+Kernel32.ReadConsole", "Interop+Kernel32.DeviceIoControl", "Interop+Winsock.", "Interop+NtDll.Nt",
        "System.Net.Sockets.SocketPal.", "System.ConsolePal.Read",
        // .NET Framework reaches the operating system through stubs that have no name of their own, so the method that
        // calls the stub is the innermost frame that says what the thread is doing.
        "System.IO.__ConsoleStream.", "System.IO.FileStream.ReadFileNative", "System.IO.FileStream.WriteFileNative", "System.IO.FileStream.FlushOSBuffer",
        "System.IO.Pipes.PipeStream.ReadFileNative", "System.IO.Pipes.PipeStream.WriteFileNative", "System.IO.Pipes.NamedPipeServerStream.WaitForConnection",
        "System.Net.Sockets.Socket.Receive", "System.Net.Sockets.Socket.Send", "System.Net.Sockets.Socket.Accept", "System.Net.Sockets.Socket.Connect",
        "System.Net.Sockets.Socket.Poll", "System.Net.Sockets.Socket.Select", "System.Net.Sockets.Socket.DoConnect",
    ];

    private static readonly string[] PumpMethods = ["GetMessageW", "GetMessage", "MsgWaitForMultipleObjectsEx", "MsgWaitForMultipleObjects", "WaitMessage"];

    private static readonly string[] UiLoops =
    [
        "System.Windows.Threading.Dispatcher.PushFrameImpl", "System.Windows.Forms.Application+ThreadContext.RunMessageLoop",
        "System.Windows.Forms.Application+ComponentManager.", "Avalonia.Threading.Dispatcher.MainLoop", "Avalonia.Threading.Dispatcher.PushFrame",
    ];

    private static readonly string[] PoolWorkers =
    [
        "System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart", "System.Threading.ThreadPoolWorkQueue.Dispatch",
        "System.Threading.PortableThreadPool+IOCompletionPoller.", "System.Threading._ThreadPoolWaitCallback.", "System.Threading._IOCompletionCallback.",
        // The desktop runtime fires timers on a pool thread, which has no other managed frame under them.
        "System.Threading.TimerQueue.AppDomainTimerCallback", "System.Threading.TimerQueue.FireNextTimers",
    ];

    private static readonly string[] RuntimeHelpers =
    [
        "System.Threading.PortableThreadPool+GateThread.", "System.Threading.PortableThreadPool+WaitThread.", "System.Diagnostics.Tracing.CounterGroup.",
        "System.Diagnostics.Tracing.EventPipeEventProvider.Callback", "System.Diagnostics.Tracing.EventPipeEventDispatcher.",
        "System.Net.Sockets.SocketAsyncEngine.EventLoop",
    ];

    private static readonly string[] ThreadStartModules =
    [
        "ntdll", "kernel32", "kernelbase", "wow64", "wow64cpu", "wow64win", "mscoree", "mscoreei",
        // The kernel, where every waiting thread's stack ends.
        "ntoskrnl", "ntkrnlmp", "hal", "win32k", "win32kbase", "win32kfull", "win32u",
    ];

    /// <summary>What the desktop runtime waits through besides the modules above: itself, and on a thread with a message queue the calls that keep the queue served.</summary>
    private static readonly string[] RuntimeWaitModules = ["clr", "user32", "combase", "ole32"];

    /// <summary>
    /// Framework types whose methods are the runtime's own services under a managed name. When one of them blocks
    /// inside the runtime it is doing what it was asked (starting a thread, loading an assembly, collecting), not
    /// waiting for a lock.
    /// </summary>
    private static readonly string[] RuntimeServices =
    [
        "System.Threading.Thread.", "System.GC.", "System.AppDomain.", "System.Environment.", "System.Reflection.", "System.RuntimeType", "System.Activator.",
        "System.Runtime.InteropServices.", "System.Runtime.CompilerServices.RuntimeHelpers.", "System.Runtime.Remoting.",
    ];

    private static readonly string[] FrameworkModules =
    [
        "System", "Microsoft", "mscorlib", "netstandard", "WindowsBase", "PresentationCore", "PresentationFramework", "PresentationUI", "ReachFramework",
        "UIAutomationClient", "UIAutomationClientSideProviders", "UIAutomationProvider", "UIAutomationTypes", "WindowsFormsIntegration", "DirectWriteForwarder",
        "Accessibility", "PresentationNative", "wpfgfx", "PenImc", "D3DCompiler",
    ];

    /// <summary>The type and method of a runtime name with generic instantiations and the parameter list removed, for matching.</summary>
    public static string Key(string rawName)
    {
        int end = ParameterStart(rawName);
        var text = end < 0 ? rawName.AsSpan() : rawName.AsSpan(0, end);
        if (text.IndexOf('[') < 0) return text.ToString();
        var builder = new StringBuilder(text.Length);
        int depth = 0;
        foreach (char c in text)
        {
            if (c == '[') depth++;
            else if (c == ']') depth--;
            else if (depth == 0) builder.Append(c);
        }
        return builder.ToString();
    }

    public static FrameRole Role(string key)
    {
        if (key.EndsWith("SynchronizationContext.Wait", StringComparison.Ordinal) || key is "System.Threading.SynchronizationContext.WaitHelper" or "System.Threading.SynchronizationContext.InvokeWaitMethodHelper") return FrameRole.WaitRelay;
        if (key.Contains("IL_STUB", StringComparison.Ordinal) || key.StartsWith("dynamicClass.", StringComparison.Ordinal) || key.StartsWith("ILStubClass.", StringComparison.Ordinal)) return FrameRole.Stub;
        if (StartsWithAny(key, IdleOwners)) return FrameRole.IdleOwner;
        if (IsMessagePump(key)) return FrameRole.MessagePump;
        if (StartsWithAny(key, Sleeps)) return FrameRole.Sleep;
        if (StartsWithAny(key, Locks)) return FrameRole.LockEnter;
        if (StartsWithAny(key, TaskWaits)) return FrameRole.TaskWait;
        if (StartsWithAny(key, Waits)) return FrameRole.Wait;
        return StartsWithAny(key, Ios) ? FrameRole.Io : FrameRole.None;
    }

    /// <summary>Frames between a blocking primitive and the code that chose to block: scanning continues through them.</summary>
    public static bool IsWaitPlumbing(string key, FrameRole role) => role != FrameRole.None
        || key.StartsWith("System.Threading.", StringComparison.Ordinal) || key.StartsWith("Interop+", StringComparison.Ordinal)
        || key.StartsWith("System.Runtime.CompilerServices.", StringComparison.Ordinal);

    public static ThreadMarkers Markers(string key)
    {
        var markers = ThreadMarkers.None;
        if (StartsWithAny(key, UiLoops)) markers |= ThreadMarkers.UiLoop;
        if (StartsWithAny(key, PoolWorkers)) markers |= ThreadMarkers.PoolWorker;
        if (key.StartsWith("System.Threading.TimerQueue.TimerThread", StringComparison.Ordinal)) markers |= ThreadMarkers.Timer;
        if (StartsWithAny(key, RuntimeHelpers)) markers |= ThreadMarkers.Runtime;
        return markers;
    }

    /// <summary>The runtime's own frames at the bottom of every thread it starts for <c>new Thread(...)</c>.</summary>
    public static bool IsThreadStart(string key) => key.StartsWith("System.Threading.Thread.Start", StringComparison.Ordinal)
        || key.StartsWith("System.Threading.Thread+StartHelper.", StringComparison.Ordinal) || key.StartsWith("System.Threading.ExecutionContext.Run", StringComparison.Ordinal)
        || key.StartsWith("System.Threading.ThreadHelper.", StringComparison.Ordinal);

    /// <summary>The native modules every thread starts in or waits in, whatever it does in between: they say nothing about a thread.</summary>
    public static bool IsThreadStartModule(string module)
    {
        foreach (string name in ThreadStartModules) if (module.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>A native module the desktop runtime's own waits pass through. A wait that also passes through anything else is a call the runtime made for the program, such as one to a COM object.</summary>
    public static bool IsRuntimeWaitModule(string module)
    {
        foreach (string name in RuntimeWaitModules) if (module.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        return IsThreadStartModule(module);
    }

    /// <summary>True for a framework method that is one of the runtime's services, which blocks inside the runtime for reasons of its own.</summary>
    public static bool IsRuntimeService(string key) => StartsWithAny(key, RuntimeServices);

    /// <summary>An entry point: <c>Main</c>, or the method the compiler generates for top-level statements.</summary>
    public static bool IsEntryPoint(string key) => key.EndsWith(".Main", StringComparison.Ordinal) || key.EndsWith(".<Main>$", StringComparison.Ordinal) || key.EndsWith(".<Main>", StringComparison.Ordinal);

    /// <summary>
    /// Framework code is recognized by where its module lives (a shared framework directory) or by its name. Everything
    /// else, including packages an application ships, counts as the application's code.
    /// </summary>
    public static bool IsUserModule(string module, string modulePath)
    {
        if (module.Length == 0) return false;
        string path = modulePath.Replace('\\', '/');
        if (path.Contains("/shared/Microsoft.", StringComparison.OrdinalIgnoreCase) || path.Contains("/Microsoft.NET/Framework", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (string name in FrameworkModules)
            if (module.Equals(name, StringComparison.OrdinalIgnoreCase) || (module.Length > name.Length && module[name.Length] == '.' && module.StartsWith(name, StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    /// <summary>
    /// <c>Shop.Orders+&lt;LoadAsync&gt;d__4.MoveNext()</c> becomes <c>Shop.Orders.LoadAsync() [async]</c>,
    /// <c>Shop.Orders+&lt;&gt;c__DisplayClass1_0.&lt;Run&gt;b__0()</c> becomes <c>Shop.Orders.Run() [lambda]</c>, and IL type names become C# ones.
    /// </summary>
    public static string Display(string rawName)
    {
        if (rawName.Length == 0) return "?";
        int open = ParameterStart(rawName);
        string name = open < 0 ? rawName : rawName[..open];
        string parameters = open < 0 ? "" : SimplifyParameters(rawName[open..]);
        string suffix = "";
        int dot = LastMemberDot(name);
        string type = dot < 0 ? "" : name[..dot], method = dot < 0 ? name : name[(dot + 1)..];
        // An async or iterator state machine: the method the developer wrote is in the type name.
        int machine = type.LastIndexOf("+<", StringComparison.Ordinal);
        if (method == "MoveNext" && machine >= 0 && type.IndexOf(">d__", machine, StringComparison.Ordinal) is int close and > 0)
        {
            method = type[(machine + 2)..close];
            type = type[..machine];
            parameters = "()";
            suffix = " [async]";
        }
        else if (method.StartsWith('<') && method.IndexOf('>') is int end and > 1)
        {
            string generated = method[(end + 1)..];
            string owner = method[1..end];
            if (generated.StartsWith("b__", StringComparison.Ordinal))
            {
                method = owner;
                suffix = " [lambda]";
                parameters = "()";
            }
            else if (generated.StartsWith("g__", StringComparison.Ordinal))
            {
                int bar = generated.IndexOf('|');
                method = owner + "." + (bar > 3 ? generated[3..bar] : generated[3..]);
                suffix = " [local]";
            }
        }
        // Closure classes carry no name of their own.
        int closure = type.IndexOf("+<>c", StringComparison.Ordinal);
        if (closure >= 0) type = type[..closure];
        type = SimplifyTypeName(type).Replace('+', '.');
        return (type.Length == 0 ? method : type + "." + method) + parameters + suffix;
    }

    private static bool IsMessagePump(string key)
    {
        int dot = key.LastIndexOf('.');
        if (dot < 0) return false;
        var method = key.AsSpan(dot + 1);
        bool pump = false;
        foreach (string name in PumpMethods) if (method.SequenceEqual(name))
        {
            pump = true;
            break;
        }
        if (!pump) return false;
        var type = key.AsSpan(0, dot);
        return type.Contains("NativeMethods", StringComparison.Ordinal) || type.Contains("PInvoke", StringComparison.Ordinal) || type.Contains("User32", StringComparison.Ordinal)
            || type.SequenceEqual("System.Windows.Threading.Dispatcher");
    }

    private static bool StartsWithAny(string key, string[] prefixes)
    {
        foreach (string prefix in prefixes) if (key.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The parenthesis that opens the parameter list: the first one outside a generic instantiation.</summary>
    private static int ParameterStart(string rawName)
    {
        int depth = 0;
        for (int i = 0; i < rawName.Length; i++)
        {
            char c = rawName[i];
            if (c == '[') depth++;
            else if (c == ']') depth--;
            else if (c == '(' && depth == 0) return i;
        }
        return -1;
    }

    /// <summary>The dot between the type and the method, skipping dots inside generic arguments and in explicit interface names.</summary>
    private static int LastMemberDot(string name)
    {
        int depth = 0;
        int angle = 0;
        for (int i = name.Length - 1; i > 0; i--)
        {
            char c = name[i];
            if (c == ']') depth++;
            else if (c == '[') depth--;
            else if (c == '>') angle++;
            else if (c == '<') angle--;
            // ".ctor" and ".cctor" start with the dot that would otherwise look like the separator.
            else if (c == '.' && depth == 0 && angle == 0) return name[i - 1] == '.' ? i - 1 : i;
        }
        return -1;
    }

    private static string SimplifyParameters(string parameters)
    {
        var text = new StringBuilder(parameters);
        text.Replace("value class ", "").Replace("class ", "").Replace("valuetype ", "").Replace("!!", "T").Replace("!", "T");
        string result = text.ToString();
        foreach (var (il, csharp) in Primitives) result = ReplaceWord(result, il, csharp);
        return ShortenNamespaces(result).Replace(",", ", ");
    }

    private static string SimplifyTypeName(string type)
    {
        if (type.IndexOf('[') < 0 && type.IndexOf('`') < 0) return type;
        var builder = new StringBuilder(type.Length);
        for (int i = 0; i < type.Length; i++)
        {
            char c = type[i];
            if (c == '`')
            {
                while (i + 1 < type.Length && char.IsDigit(type[i + 1])) i++;
                continue;
            }
            if (c != '[')
            {
                builder.Append(c);
                continue;
            }
            int close = MatchingBracket(type, i);
            if (close < 0)
            {
                builder.Append(c);
                continue;
            }
            string arguments = type[(i + 1)..close];
            foreach (var (il, csharp) in Primitives) arguments = ReplaceWord(arguments, il, csharp);
            builder.Append('<').Append(ShortenNamespaces(SimplifyTypeName(arguments)).Replace(",", ", ")).Append('>');
            i = close;
        }
        return builder.ToString();
    }

    private static int MatchingBracket(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>Drops the namespace of each type in a parameter or argument list: the method's own type keeps its namespace.</summary>
    private static string ShortenNamespaces(string list)
    {
        var builder = new StringBuilder(list.Length);
        int start = 0;
        for (int i = 0; i <= list.Length; i++)
        {
            if (i < list.Length && (char.IsLetterOrDigit(list[i]) || list[i] is '.' or '_' or '`' or '+')) continue;
            if (i > start)
            {
                var word = list.AsSpan(start, i - start);
                int dot = word.LastIndexOf('.');
                builder.Append(dot >= 0 && dot < word.Length - 1 ? word[(dot + 1)..] : word);
            }
            if (i < list.Length) builder.Append(list[i]);
            start = i + 1;
        }
        return builder.ToString();
    }

    private static string ReplaceWord(string text, string word, string replacement)
    {
        int index = text.IndexOf(word, StringComparison.Ordinal);
        if (index < 0) return text;
        var builder = new StringBuilder(text.Length);
        int position = 0;
        while (index >= 0)
        {
            int end = index + word.Length;
            bool startsWord = index == 0 || !(char.IsLetterOrDigit(text[index - 1]) || text[index - 1] is '.' or '_');
            bool endsWord = end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] is '.' or '_' or '`');
            builder.Append(text, position, index - position).Append(startsWord && endsWord ? replacement : word);
            position = end;
            index = text.IndexOf(word, position, StringComparison.Ordinal);
        }
        return builder.Append(text, position, text.Length - position).ToString();
    }
}
