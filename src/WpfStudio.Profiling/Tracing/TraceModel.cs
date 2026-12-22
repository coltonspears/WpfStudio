using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

internal sealed record TraceFrameInfo(string Method, string Module, string ModulePath, bool IsUserCode, string Key, FrameRole Role, ThreadMarkers Markers);

/// <summary>
/// Call stacks as a tree: a node is a method called from its parent's method. Node 0 is the root of every stack and has
/// no frame. A parent always has a smaller id than its children, so one backward pass turns self values into inclusive ones.
/// </summary>
internal sealed class StackTable
{
    private readonly Dictionary<long, int> _index = [];
    private readonly List<int> _parent = [-1];
    private readonly List<int> _frame = [-1];
    private int[]? _childStart;
    private int[]? _children;
    public int Count => _parent.Count;
    public int Parent(int node) => _parent[node];
    public int Frame(int node) => _frame[node];

    public int Intern(int parent, int frame)
    {
        long key = ((long)parent << 32) | (uint)frame;
        if (_index.TryGetValue(key, out int node)) return node;
        node = _parent.Count;
        _parent.Add(parent);
        _frame.Add(frame);
        _index[key] = node;
        _childStart = null;
        return node;
    }

    public bool TryFind(int parent, int frame, out int node) => _index.TryGetValue(((long)parent << 32) | (uint)frame, out node);

    public ReadOnlySpan<int> Children(int node)
    {
        if (_childStart is null) BuildChildren();
        return _children.AsSpan(_childStart![node], _childStart[node + 1] - _childStart[node]);
    }

    public int Depth(int node)
    {
        int depth = 0;
        for (int current = node; current > 0; current = _parent[current]) depth++;
        return depth;
    }

    private void BuildChildren()
    {
        int count = _parent.Count;
        var start = new int[count + 1];
        for (int node = 1; node < count; node++) start[_parent[node] + 1]++;
        for (int node = 0; node < count; node++) start[node + 1] += start[node];
        var children = new int[Math.Max(0, count - 1)];
        var next = (int[])start.Clone();
        for (int node = 1; node < count; node++) children[next[_parent[node]]++] = node;
        _children = children;
        _childStart = start;
    }
}

internal sealed class TraceThread(int id)
{
    public int Id { get; } = id;
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Thread";
    public ThreadMarkers Markers { get; set; }
    public double FirstMs { get; set; } = double.MaxValue;
    public double LastMs { get; set; }
    public int Samples { get; set; }
    public double[] StateMs { get; } = new double[8];
    public double ActiveMs => StateMs[(int)TraceThreadState.Running] + StateMs[(int)TraceThreadState.Native];

    public double BlockedMs => StateMs[(int)TraceThreadState.Waiting] + StateMs[(int)TraceThreadState.Lock] + StateMs[(int)TraceThreadState.Sleep]
        + StateMs[(int)TraceThreadState.Io] + StateMs[(int)TraceThreadState.BlockedOnTask];
}

internal sealed class TraceEventRecord(TraceEventKind kind, double timeMs, double durationMs, int threadId, int stack, string title, string detail)
{
    public TraceEventKind Kind { get; } = kind;
    public double TimeMs { get; } = timeMs;
    public double DurationMs { get; } = durationMs;
    public int ThreadId { get; } = threadId;
    public int Stack { get; } = stack;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public double Value { get; init; }
    public IReadOnlyList<TraceProperty> Properties { get; init; } = [];
    /// <summary>Identifies a span so its children can find it.</summary>
    public string? Key { get; init; }
    public string? ParentKey { get; init; }
    public int ParentEventId { get; set; } = -1;
    public double EndMs => TimeMs + DurationMs;
}

/// <summary>A trace read into memory: interned frames and stacks, time-ordered samples and events. Immutable once built.</summary>
internal sealed class TraceModel
{
    public required string Source { get; init; }
    public required string ProcessName { get; init; }
    public required int ProcessId { get; init; }
    public required string CommandLine { get; init; }
    public required string Runtime { get; init; }
    public required int ProcessorCount { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required double DurationMs { get; init; }
    public required long EventCount { get; init; }
    public required long LostEvents { get; init; }
    public required bool IsComplete { get; init; }
    public required double SampleIntervalMs { get; init; }
    /// <summary>
    /// True when Windows measured the samples (a .NET Framework recording): each one is a millisecond on a processor or
    /// a stretch off it, with native frames. False when the runtime sampled its managed threads and the rest is derived.
    /// </summary>
    public bool Measured { get; init; }
    public required TraceFrameInfo[] Frames { get; init; }
    public required StackTable Stacks { get; init; }
    public required TraceThread[] Threads { get; init; }
    public required double[] SampleTime { get; init; }
    /// <summary>Index into <see cref="Threads"/>.</summary>
    public required int[] SampleThread { get; init; }
    public required int[] SampleStack { get; init; }
    public required byte[] SampleState { get; init; }
    public required float[] SampleWeight { get; init; }
    public required TraceEventRecord[] Events { get; init; }
    public required TraceCounterSeries[] Counters { get; init; }
    public int SampleCount => SampleTime.Length;
}

/// <summary>
/// Collects what a trace file (or a test) reports and derives the rest: how long each sample stands for, what each
/// thread was doing, which threads are UI threads, and where those stopped pumping messages.
/// </summary>
internal sealed class TraceModelBuilder
{
    /// <summary>A UI thread away from its message loop for this long is reported.</summary>
    public const double UiFreezeThresholdMs = 150;
    private readonly List<TraceFrameInfo> _frames = [];
    private readonly Dictionary<(string Name, string Module), int> _frameIndex = [];
    private readonly StackTable _stacks = new();
    private readonly List<(double Time, int Thread, int Stack, bool Managed, byte State, float Weight)> _samples = [];
    private readonly Dictionary<string, int> _nativeFrames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, byte> _waitKinds = [];
    private readonly Dictionary<int, string> _threadNames = [];
    private readonly HashSet<int> _managedNodes = [];
    private bool _measured;
    private readonly List<TraceEventRecord> _events = [];
    private readonly Dictionary<string, (string Display, string Unit, List<TraceCounterPoint> Points)> _counters = new(StringComparer.Ordinal);
    public string Source { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public int ProcessId { get; set; }
    public string CommandLine { get; set; } = "";
    public string Runtime { get; set; } = "";
    public int ProcessorCount { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public double DurationMs { get; set; }
    public long EventCount { get; set; }
    public long LostEvents { get; set; }
    public bool IsComplete { get; set; } = true;
    /// <summary>How often the processors were sampled, for a trace whose samples carry their own length.</summary>
    public double SampleIntervalMs { get; set; }

    /// <summary>Set by a reader whose samples are measured, even when the recording turned out to hold none.</summary>
    public bool Measured
    {
        get => _measured;
        set => _measured = value;
    }

    public StackTable Stacks => _stacks;

    public int Frame(string rawName, string module, string modulePath = "")
    {
        if (_frameIndex.TryGetValue((rawName, module), out int id)) return id;
        string key = FrameNames.Key(rawName);
        id = _frames.Count;
        _frames.Add(new(FrameNames.Display(rawName), module, modulePath, FrameNames.IsUserModule(module, modulePath), key, FrameNames.Role(key), FrameNames.Markers(key)));
        _frameIndex[(rawName, module)] = id;
        return id;
    }

    /// <summary>
    /// A stretch of a native module's code. No symbol files are read, so the module is all there is to say; it is
    /// skipped when the frames below it decide what a thread waits for.
    /// </summary>
    public int NativeFrame(string file, string path = "")
    {
        if (_nativeFrames.TryGetValue(file, out int id)) return id;
        string name = "[native code in " + file + "]";
        id = _frames.Count;
        _frames.Add(new(name, System.IO.Path.GetFileNameWithoutExtension(file), path, false, name, FrameRole.Native, ThreadMarkers.None));
        _nativeFrames[file] = id;
        return id;
    }

    public bool IsNative(int frame) => _frames[frame].Role == FrameRole.Native;

    /// <summary>
    /// Gives each managed module the spelling the runtime reported for its file, so that a module has one name
    /// whichever way its recording first heard of it. Methods are compared between recordings by name and module.
    /// </summary>
    public void SpellModules(IReadOnlyDictionary<string, string> paths)
    {
        for (int i = 0; i < _frames.Count; i++)
        {
            var frame = _frames[i];
            if (frame.Role == FrameRole.Native || frame.ModulePath.Length == 0 || !paths.TryGetValue(frame.ModulePath, out string? path)) continue;
            int slash = path.LastIndexOfAny(['\\', '/']);
            string name = slash >= 0 ? path[(slash + 1)..] : path;
            int extension = name.LastIndexOf('.');
            if (extension > 0) name = name[..extension];
            // Only the spelling changes: a native image keeps the name of the assembly it was compiled from.
            _frames[i] = frame with { Module = name.Equals(frame.Module, StringComparison.OrdinalIgnoreCase) ? name : frame.Module, ModulePath = path };
        }
    }

    /// <summary>
    /// Adds a frame to a stack of a recording that has native frames. Without symbol files a native frame says only
    /// which module it is in, so a run of frames in one module is one frame. The native frames under a thread's first
    /// managed frame are Windows and the runtime starting the thread: they are dropped, so that a thread's managed
    /// entry point is where its stacks start. A stack with no managed frame keeps all of its modules.
    /// </summary>
    public int Push(int node, int frame)
    {
        if (IsNative(frame))
        {
            if (node != 0 && _stacks.Frame(node) == frame) return node;
            int child = _stacks.Intern(node, frame);
            if (_managedNodes.Contains(node)) _managedNodes.Add(child);
            return child;
        }
        int managed = _stacks.Intern(_managedNodes.Contains(node) ? node : 0, frame);
        _managedNodes.Add(managed);
        return managed;
    }

    /// <summary>True for a stack built with <see cref="Push"/> that has a managed frame.</summary>
    public bool HasManagedFrame(int node) => _managedNodes.Contains(node);

    /// <summary>
    /// The stack of a thread that is off the processor, as its code sees it: without the native frames above its
    /// innermost managed frame, which are the runtime and Windows carrying out the wait. The time then belongs to the
    /// method that waits, as it does in a recording that has managed frames only. A wait inside a native function the
    /// program called keeps the module that was called, which is the only thing that says where the wait is.
    /// </summary>
    public int WaitStack(int node)
    {
        if (!_managedNodes.Contains(node)) return node;
        // A synchronization context that does the waiting for the runtime is part of how the wait is carried out too.
        int relay = 0;
        for (int current = node; current != 0; current = _stacks.Parent(current))
        {
            var role = _frames[_stacks.Frame(current)].Role;
            if (role == FrameRole.WaitRelay) relay = current;
            else if (role is not (FrameRole.Native or FrameRole.Stub)) break;
        }
        if (relay != 0) node = _stacks.Parent(relay);
        int called = 0;
        while (node != 0 && IsNative(_stacks.Frame(node))) (called, node) = (node, _stacks.Parent(node));
        return relay == 0 && called != 0 && _frames[_stacks.Frame(node)].Role == FrameRole.Stub ? called : node;
    }

    /// <summary>
    /// True when the method that waits called straight into the desktop runtime and the runtime itself blocked: no
    /// wait method in between, no stub to a native function, and nothing but the runtime and Windows between the
    /// method and the wait. That is what entering a lock another thread holds looks like, because the desktop runtime
    /// enters a lock in native code the compiler calls directly. It is also what waiting for the runtime's own locks
    /// looks like, as when another thread is running the static constructor this one needs.
    /// </summary>
    public bool BlocksInRuntime(int node)
    {
        int inner = 0;
        bool runtimeOnly = true;
        for (int current = node; current > 0; current = _stacks.Parent(current))
        {
            var frame = _frames[_stacks.Frame(current)];
            if (frame.Role == FrameRole.Native)
            {
                runtimeOnly &= FrameNames.IsRuntimeWaitModule(frame.Module);
                inner = current;
                continue;
            }
            // What a context that relays the wait calls is its own business: only the frames between it and the waiting method count.
            if (frame.Role is FrameRole.Stub or FrameRole.WaitRelay)
            {
                runtimeOnly = true;
                inner = current;
                continue;
            }
            return inner != 0 && runtimeOnly && _frames[_stacks.Frame(inner)] is { Role: FrameRole.Native } called
                && called.Module.Equals("clr", StringComparison.OrdinalIgnoreCase) && !FrameNames.IsRuntimeService(frame.Key);
        }
        return false;
    }

    public int Stack(int parent, int frame) => _stacks.Intern(parent, frame);

    public string FrameName(int frame) => _frames[frame].Method;

    /// <summary>Interns a stack given outermost frame first. Frames are raw runtime names; the module applies to all of them.</summary>
    public int Stack(string module, params string[] framesFromRoot)
    {
        int node = 0;
        foreach (string frame in framesFromRoot)
        {
            bool windows = frame.StartsWith("System.Windows.", StringComparison.Ordinal) || frame.StartsWith("MS.", StringComparison.Ordinal);
            bool core = frame.StartsWith("System.", StringComparison.Ordinal) || frame.StartsWith("Interop+", StringComparison.Ordinal);
            node = _stacks.Intern(node, Frame(frame, windows ? "WindowsBase" : core ? "System.Private.CoreLib" : module));
        }
        return node;
    }

    public void AddSample(double timeMs, int threadId, int stack, bool managed) => _samples.Add((timeMs, threadId, stack, managed, byte.MaxValue, 0));

    /// <summary>
    /// A sample whose state and length were measured, not derived from its neighbours. A trace holds samples of one
    /// kind only: with one of these in it, no sample is weighed against the next.
    /// </summary>
    public void AddSample(double timeMs, int threadId, int stack, TraceThreadState state, double weightMs)
    {
        _samples.Add((timeMs, threadId, stack, false, (byte)state, (float)weightMs));
        _measured = true;
    }

    /// <summary>The name the operating system has for a thread, used when its frames do not say what it is.</summary>
    public void NameThread(int threadId, string name)
    {
        if (!string.IsNullOrWhiteSpace(name)) _threadNames[threadId] = name.Trim();
    }

    public void AddEvent(TraceEventRecord record) => _events.Add(record);

    public void AddCounter(string name, string displayName, string unit, double timeMs, double value)
    {
        if (!_counters.TryGetValue(name, out var series)) _counters[name] = series = (displayName, unit, []);
        series.Points.Add(new(timeMs, value));
    }

    public TraceModel Build()
    {
        var frames = _frames.ToArray();
        _samples.Sort(static (a, b) => a.Time.CompareTo(b.Time));
        int count = _samples.Count;
        var time = new double[count];
        var threadIndex = new int[count];
        var stack = new int[count];
        var state = new byte[count];
        var weight = new float[count];
        var threads = new List<TraceThread>();
        var threadLookup = new Dictionary<int, int>();
        for (int i = 0; i < count; i++)
        {
            var sample = _samples[i];
            if (!threadLookup.TryGetValue(sample.Thread, out int index))
            {
                threadLookup[sample.Thread] = index = threads.Count;
                threads.Add(new(sample.Thread));
            }
            time[i] = sample.Time;
            threadIndex[i] = index;
            stack[i] = sample.Stack;
            // A thread with no managed frame is a runtime helper or a native thread: nothing here can say what it does.
            state[i] = sample.State != byte.MaxValue ? sample.State : sample.Managed ? (byte)TraceThreadState.Running
                : sample.Stack == 0 ? (byte)TraceThreadState.Idle : (byte)(WaitKind(sample.Stack) ?? TraceThreadState.Native);
            weight[i] = sample.Weight;
        }
        double interval = _measured ? (SampleIntervalMs > 0 ? SampleIntervalMs : 1) : Weigh(time, threadIndex, weight, threads.Count);
        var markers = NodeMarkers(frames);
        for (int i = 0; i < count; i++)
        {
            var thread = threads[threadIndex[i]];
            thread.Samples++;
            thread.FirstMs = Math.Min(thread.FirstMs, time[i]);
            thread.LastMs = Math.Max(thread.LastMs, time[i] + weight[i]);
            thread.StateMs[state[i]] += weight[i];
            thread.Markers |= markers[stack[i]];
        }
        NameThreads(threads, threadIndex, stack, frames);
        AddUiFreezes(threads, time, threadIndex, stack, state, weight, frames);
        var events = _events.OrderBy(e => e.TimeMs).ToArray();
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < events.Length; i++) if (events[i].Key is string key) byKey[key] = i;
        foreach (var record in events)
            if (record.ParentKey is string parent && byKey.TryGetValue(parent, out int parentId)) record.ParentEventId = parentId;
        double duration = Math.Max(DurationMs, count > 0 ? time[^1] + weight[^1] : 0);
        if (events.Length > 0) duration = Math.Max(duration, events.Max(e => e.EndMs));
        return new()
        {
            Source = Source, ProcessName = ProcessName, ProcessId = ProcessId, CommandLine = CommandLine, Runtime = Runtime, ProcessorCount = ProcessorCount,
            StartedAt = StartedAt, DurationMs = duration, EventCount = EventCount, LostEvents = LostEvents, IsComplete = IsComplete, SampleIntervalMs = interval, Measured = _measured,
            Frames = frames, Stacks = _stacks, Threads = [.. threads], SampleTime = time, SampleThread = threadIndex, SampleStack = stack, SampleState = state,
            SampleWeight = weight, Events = events,
            Counters = [.. _counters.Select(pair => new TraceCounterSeries(pair.Key, pair.Value.Display, pair.Value.Unit, pair.Value.Points.OrderBy(p => p.TimeMs).ToArray()))],
        };
    }

    /// <summary>
    /// A sample stands for the time until the same thread's next sample. A long gap means the sampler was held up (a
    /// blocking collection suspends it), so a sample never stands for more than twenty intervals.
    /// </summary>
    private static double Weigh(double[] time, int[] threadIndex, float[] weight, int threadCount)
    {
        var previous = new int[threadCount];
        Array.Fill(previous, -1);
        var deltas = new List<double>();
        for (int i = 0; i < time.Length; i++)
        {
            int last = previous[threadIndex[i]];
            if (last >= 0)
            {
                double delta = time[i] - time[last];
                weight[last] = (float)delta;
                if (deltas.Count < 200_000 && delta > 0) deltas.Add(delta);
            }
            previous[threadIndex[i]] = i;
        }
        deltas.Sort();
        double interval = deltas.Count == 0 ? 1 : deltas[deltas.Count / 2];
        float cap = (float)Math.Max(interval * 20, 20);
        for (int i = 0; i < weight.Length; i++) if (weight[i] > cap) weight[i] = cap;
        foreach (int last in previous) if (last >= 0) weight[last] = (float)interval;
        return interval;
    }

    /// <summary>
    /// What a thread that is not running managed code waits for, judged from its innermost frames; null when they do
    /// not say. Marshalling stubs and native code are looked through: the managed method that called them decides.
    /// </summary>
    public TraceThreadState? WaitKind(int node)
    {
        if (_waitKinds.TryGetValue(node, out byte known)) return known == byte.MaxValue ? null : (TraceThreadState)known;
        var leaf = FrameRole.None;
        bool first = true, task = false, lockEnter = false;
        var result = (TraceThreadState?)null;
        int scanned = 0;
        for (int current = node; current > 0 && scanned < 16; current = _stacks.Parent(current))
        {
            var frame = _frames[_stacks.Frame(current)];
            if (frame.Role is FrameRole.Stub or FrameRole.Native or FrameRole.WaitRelay) continue;
            scanned++;
            if (first)
            {
                leaf = frame.Role;
                first = false;
            }
            if (frame.Role is FrameRole.IdleOwner or FrameRole.MessagePump)
            {
                result = TraceThreadState.Idle;
                break;
            }
            if (frame.Role == FrameRole.TaskWait) task = true;
            if (frame.Role == FrameRole.LockEnter) lockEnter = true;
            if (!FrameNames.IsWaitPlumbing(frame.Key, frame.Role)) break;
        }
        result ??= leaf switch
        {
            FrameRole.Sleep => TraceThreadState.Sleep,
            FrameRole.LockEnter => TraceThreadState.Lock,
            FrameRole.Wait or FrameRole.TaskWait when lockEnter => TraceThreadState.Lock,
            FrameRole.Wait or FrameRole.TaskWait when task => TraceThreadState.BlockedOnTask,
            FrameRole.Wait or FrameRole.TaskWait => TraceThreadState.Waiting,
            FrameRole.Io => TraceThreadState.Io,
            _ => null,
        };
        _waitKinds[node] = result is null ? byte.MaxValue : (byte)result.Value;
        return result;
    }

    private ThreadMarkers[] NodeMarkers(TraceFrameInfo[] frames)
    {
        var markers = new ThreadMarkers[_stacks.Count];
        for (int node = 1; node < markers.Length; node++)
        {
            int parent = _stacks.Parent(node);
            var frame = frames[_stacks.Frame(node)];
            markers[node] = markers[parent] | frame.Markers;
            if (parent == 0 && FrameNames.IsEntryPoint(frame.Key)) markers[node] |= ThreadMarkers.Main;
        }
        return markers;
    }

    private void NameThreads(List<TraceThread> threads, int[] threadIndex, int[] stack, TraceFrameInfo[] frames)
    {
        // The method a thread started in: the outermost frame that is not the runtime starting a thread. A thread's first
        // sample can land inside that start code, so the search goes on until a sample shows what the thread runs.
        var entry = new string?[threads.Count];
        var found = new bool[threads.Count];
        var path = new List<int>();
        for (int i = 0; i < stack.Length; i++)
        {
            int thread = threadIndex[i];
            if (found[thread] || stack[i] == 0) continue;
            path.Clear();
            for (int node = stack[i]; node > 0; node = _stacks.Parent(node)) path.Add(_stacks.Frame(node));
            if (frames[path[^1]].Role != FrameRole.Native) entry[thread] ??= ShortName(frames[path[^1]].Method);
            for (int depth = path.Count - 1; depth >= 0; depth--)
            {
                var frame = frames[path[depth]];
                // Native code under a thread's first managed frame is the operating system and the runtime starting it.
                if (FrameNames.IsThreadStart(frame.Key) || frame.Role == FrameRole.Native) continue;
                (entry[thread], found[thread]) = (ShortName(frame.Method), true);
                break;
            }
        }
        int pool = 0, plain = 0;
        for (int i = 0; i < threads.Count; i++)
        {
            var thread = threads[i];
            var markers = thread.Markers;
            if (markers.HasFlag(ThreadMarkers.UiLoop)) (thread.Kind, thread.Name) = ("UI", markers.HasFlag(ThreadMarkers.Main) ? "Main thread (UI)" : "UI thread");
            else if (markers.HasFlag(ThreadMarkers.Main)) (thread.Kind, thread.Name) = ("Main", "Main thread");
            else if (markers.HasFlag(ThreadMarkers.Timer)) (thread.Kind, thread.Name) = ("Timer", "Timer thread");
            else if (markers.HasFlag(ThreadMarkers.Runtime)) (thread.Kind, thread.Name) = ("Runtime", "Runtime: " + (entry[i] ?? "helper"));
            else if (markers.HasFlag(ThreadMarkers.PoolWorker)) (thread.Kind, thread.Name) = ("Pool", "Pool worker " + ++pool);
            // The runtime names its own threads for the operating system (".NET Finalizer Thread").
            else if (_threadNames.TryGetValue(thread.Id, out string? given) && given.StartsWith(".NET ", StringComparison.Ordinal))
                (thread.Kind, thread.Name) = ("Runtime", "Runtime: " + (given.EndsWith(" Thread", StringComparison.Ordinal) ? given[5..^7] : given[5..]));
            else if (entry[i] is string name) (thread.Kind, thread.Name) = ("Thread", "Thread: " + name);
            else if (given is not null) (thread.Kind, thread.Name) = ("Thread", "Thread: " + given);
            else if (!_measured) (thread.Kind, thread.Name) = ("Thread", "Thread " + ++plain);
            else (thread.Kind, thread.Name) = ("Thread", NativeHome(i, threadIndex, stack, frames) is string module ? $"Native thread {++plain} ({module})" : "Native thread " + ++plain);
        }
    }

    /// <summary>
    /// The module a thread without managed frames lives in: the outermost one that is neither the operating system
    /// starting a thread nor its kernel. The render thread of a WPF application is found this way; a thread that only
    /// ever waits in the operating system's own thread pool has no such module.
    /// </summary>
    private string? NativeHome(int thread, int[] threadIndex, int[] stack, TraceFrameInfo[] frames)
    {
        int looked = 0;
        for (int i = 0; i < stack.Length && looked < 2000; i++)
        {
            if (threadIndex[i] != thread || stack[i] == 0) continue;
            looked++;
            string? home = null;
            for (int node = stack[i]; node > 0; node = _stacks.Parent(node))
            {
                var frame = frames[_stacks.Frame(node)];
                if (frame.Role != FrameRole.Native) return null;
                if (!FrameNames.IsThreadStartModule(frame.Module)) home = frame.Module;
            }
            if (home is not null) return home;
        }
        return null;
    }

    /// <summary><c>Shop.Orders.Load(int) [async]</c> becomes <c>Orders.Load</c>.</summary>
    internal static string ShortName(string method)
    {
        int open = method.IndexOf('(');
        string name = open < 0 ? method : method[..open];
        int generic = name.IndexOf('<');
        string head = generic < 0 ? name : name[..generic];
        int member = head.LastIndexOf('.');
        if (member <= 0) return name;
        int type = head.LastIndexOf('.', member - 1);
        return name[(type + 1)..];
    }

    private void AddUiFreezes(List<TraceThread> threads, double[] time, int[] threadIndex, int[] stack, byte[] state, float[] weight, TraceFrameInfo[] frames)
    {
        for (int thread = 0; thread < threads.Count; thread++)
        {
            if (!threads[thread].Markers.HasFlag(ThreadMarkers.UiLoop)) continue;
            int start = -1;
            double busy = 0;
            var selfByFrame = new Dictionary<int, double>();
            var byStack = new Dictionary<int, double>();
            void Close(double endMs)
            {
                if (start >= 0 && endMs - time[start] >= UiFreezeThresholdMs)
                {
                    double length = endMs - time[start];
                    var top = selfByFrame.OrderByDescending(pair => pair.Value).FirstOrDefault();
                    string where = selfByFrame.Count == 0 ? "" : $"Mostly in {frames[top.Key].Method} ({top.Value / Math.Max(busy, 0.001):P0} of the stretch).";
                    int heaviest = byStack.Count == 0 ? 0 : byStack.MaxBy(pair => pair.Value).Key;
                    _events.Add(new(TraceEventKind.UiFreeze, time[start], length, threads[thread].Id, heaviest, $"UI thread busy for {length:N0} ms", where));
                }
                start = -1;
                busy = 0;
                selfByFrame.Clear();
                byStack.Clear();
            }
            double last = 0;
            for (int i = 0; i < time.Length; i++)
            {
                if (threadIndex[i] != thread) continue;
                if (state[i] == (byte)TraceThreadState.Idle)
                {
                    Close(time[i]);
                    continue;
                }
                if (start < 0) start = i;
                busy += weight[i];
                last = time[i] + weight[i];
                byStack[stack[i]] = byStack.GetValueOrDefault(stack[i]) + weight[i];
                // The innermost frame that is the application's own, so the summary names code the developer can change.
                int node = stack[i];
                while (node > 0 && !frames[_stacks.Frame(node)].IsUserCode) node = _stacks.Parent(node);
                if (node == 0) node = stack[i];
                if (node > 0) selfByFrame[_stacks.Frame(node)] = selfByFrame.GetValueOrDefault(_stacks.Frame(node)) + weight[i];
            }
            Close(last);
        }
    }
}
