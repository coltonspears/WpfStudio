using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
using Microsoft.Diagnostics.Tracing.Session;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>A recording in progress, whichever way the runtime of its process lets itself be recorded.</summary>
internal interface ITraceRecording : IAsyncDisposable
{
    string Id { get; }
    string Path { get; }
    int ProcessId { get; }
    DateTimeOffset StartedAt { get; }
    bool TargetExited { get; }
    /// <summary>Every file the recording wrote, for a recording that is thrown away.</summary>
    IReadOnlyList<string> Files { get; }
    TraceRecordingStatus Status();
    Task<string> StopAsync(CancellationToken token);
}

/// <summary>
/// One recording of a .NET Framework process. The desktop runtime has no diagnostics connection, so the recording is
/// a Windows event tracing session: the kernel samples every processor and logs every context switch, with stacks,
/// and the runtime of the one process logs its collections, exceptions, lock waits and the methods it compiles. When
/// recording stops the runtime is asked to describe every method it has, which is what gives frames their names.
/// Windows lets only administrators start such a session. The kernel's part of it covers the whole machine; the file
/// reader keeps the one process.
/// </summary>
internal sealed class EtwTraceRecorder : ITraceRecording
{
    public const string NeedsAdministrator = "Recording a .NET Framework process uses Windows event tracing, which Windows allows administrators only. Close WpfStudio, start it with 'Run as administrator', and record again. Modern .NET processes need no such rights.";
    private const string SessionPrefix = "WpfStudio-Trace-";
    private const string ActivityProvider = "Microsoft-Diagnostics-DiagnosticSource";
    private const string ActivitySpec = "[AS]*:-TraceId;SpanId;ParentSpanId;Id;ParentId;Kind;DisplayName;OperationName;StartTimeTicks=StartTimeUtc.Ticks;DurationTicks=Duration.Ticks;Status;StatusDescription;Tags=TagObjects.*Enumerate";
    // GC, Loader, Jit, NGen, Contention, Exception, Threading and Stack, as for modern .NET, and StopEnumeration: a
    // process that ends while it is recorded then describes its methods on its way out, when nothing can ask it to.
    private const ulong RuntimeKeywords = 0x1 | 0x8 | 0x10 | 0x20 | 0x80 | 0x4000 | 0x8000 | 0x10000 | 0x40000000;
    private static readonly TimeSpan RundownTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RundownSilence = TimeSpan.FromSeconds(5);
    private readonly TraceEventSession _session;
    private readonly string _sessionName;
    private readonly Process _process;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _counterGate = new();
    private TimeSpan _lastCpu;
    private TimeSpan _lastCpuAt;
    private string? _error;
    private int _stopped;

    private EtwTraceRecorder(string id, string path, string processName, TraceEventSession session, string sessionName, Process process)
    {
        Id = id;
        Path = path;
        ProcessName = processName;
        ProcessId = process.Id;
        _session = session;
        _sessionName = sessionName;
        _process = process;
        try
        {
            _lastCpu = process.TotalProcessorTime;
        }
        catch (Exception ex) when (IsGone(ex)) { }
    }

    public string Id { get; }
    public string Path { get; }
    public int ProcessId { get; }
    public string ProcessName { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<string> Files => [Path, RundownPath(Path), Path + ".merged"];

    public bool TargetExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch (Exception ex) when (IsGone(ex))
            {
                return true;
            }
        }
    }

    /// <summary>True for a program that Windows hands to the desktop runtime: a managed <c>.exe</c>. A modern .NET program's <c>.exe</c> is a native host.</summary>
    public static bool IsFrameworkExecutable(string fileName)
    {
        try
        {
            if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(fileName)) return false;
            using var stream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = new PEReader(stream);
            return image.HasMetadata && image.PEHeaders.CorHeader is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>True for a running process with the desktop runtime (.NET Framework 4 or later) in it.</summary>
    public static bool IsFrameworkProcess(Process process)
    {
        try
        {
            foreach (ProcessModule module in process.Modules)
                using (module)
                    if (module.ModuleName.Equals("clr.dll", StringComparison.OrdinalIgnoreCase)) return true;
        }
        // Another user's process, one of the other bitness seen from a 32-bit process, or one that just ended.
        catch (Exception ex) when (IsGone(ex)) { }
        return false;
    }

    public static bool IsFrameworkProcess(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return IsFrameworkProcess(process);
        }
        catch (Exception ex) when (IsGone(ex))
        {
            return false;
        }
    }

    /// <summary>Whether this process may start an event tracing session; false anywhere but on Windows.</summary>
    public static bool CanRecord => OperatingSystem.IsWindows() && TraceEventSession.IsElevated() == true;

    public static EtwTraceRecorder Start(TraceRecordingRequest request)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("A .NET Framework process can only be recorded on Windows.");
        if (TraceEventSession.IsElevated() != true) throw new InvalidOperationException(NeedsAdministrator);
        if (string.IsNullOrWhiteSpace(request.OutputDirectory)) throw new ArgumentException("Choose a folder for the recording.");
        var options = request.Options ?? new();
        var providers = (options.Providers ?? []).Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => TraceRecorder.ParseProvider(text.Trim())).ToArray();
        Directory.CreateDirectory(request.OutputDirectory);
        StopOrphans();
        string id = Guid.NewGuid().ToString("N")[..12];
        string sessionName = SessionPrefix + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + id;
        if (request.Launch is { } launch)
        {
            if (string.IsNullOrWhiteSpace(launch.FileName)) throw new ArgumentException("Choose a program to start.");
            string file = System.IO.Path.GetFullPath(launch.FileName);
            string name = System.IO.Path.GetFileNameWithoutExtension(file);
            string path = FilePath(request.OutputDirectory, name);
            // The process does not exist yet, so the runtime's events are asked of every process with this program's
            // name: the session is listening before the program's first instruction.
            var session = Open(sessionName, path, options, providers, new TraceEventProviderOptions { ProcessNameFilter = [System.IO.Path.GetFileName(file)] });
            try
            {
                var start = new ProcessStartInfo(launch.FileName) { WorkingDirectory = launch.WorkingDirectory ?? System.IO.Path.GetDirectoryName(file) ?? "" };
                foreach (string argument in launch.Arguments ?? []) start.ArgumentList.Add(argument);
                foreach (var (key, value) in launch.Environment ?? new Dictionary<string, string>()) start.Environment[key] = value;
                var process = Process.Start(start) ?? throw new InvalidOperationException("The program did not start.");
                return new(id, path, name, session, sessionName, process);
            }
            catch (Exception ex)
            {
                Abandon(session, path);
                if (ex is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException) throw new InvalidOperationException($"Could not start {launch.FileName}: {ex.Message}", ex);
                throw;
            }
        }
        int processId = request.ProcessId ?? throw new ArgumentException("Choose a process to record, or a program to start.");
        if (processId == Environment.ProcessId) throw new InvalidOperationException("The profiler cannot record itself.");
        Process target;
        try
        {
            target = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException($"Process {processId} is not running.");
        }
        try
        {
            string name = target.ProcessName;
            string path = FilePath(request.OutputDirectory, name);
            var session = Open(sessionName, path, options, providers, new TraceEventProviderOptions { ProcessIDFilter = [processId] });
            return new(id, path, name, session, sessionName, target);
        }
        catch (Exception)
        {
            target.Dispose();
            throw;
        }
    }

    public TraceRecordingStatus Status()
    {
        long written = 0;
        try
        {
            written = new FileInfo(Path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new(Id, ProcessId, ProcessName, StartedAt, _clock.Elapsed.TotalSeconds, written, TargetExited, Path, Counters(), _error);
    }

    public async Task<string> StopAsync(CancellationToken token)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0) await Task.Run(() => Finish(token), CancellationToken.None).ConfigureAwait(false);
        Release();
        return Path;
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _stopped, 1);
        Release();
        return ValueTask.CompletedTask;
    }

    private void Finish(CancellationToken token)
    {
        // A process that has ended described its methods on its way out, and is not there to be asked.
        bool running = !TargetExited;
        // Sampling ends first: listing its methods is work the runtime does for the profiler, not something the program did.
        _session.Stop(noThrow: true);
        try
        {
            if (running) Rundown(token);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _error = "The runtime could not be asked to describe its methods, so some frames may have no name: " + ex.Message;
        }
        Merge();
    }

    /// <summary>
    /// Asks the runtime for the methods it compiled or loaded precompiled before and during the recording. It answers
    /// into a session of its own, whose file the main one is then merged with. Nothing says when the runtime is done,
    /// so this waits until the file stops growing, as PerfView does.
    /// </summary>
    private void Rundown(CancellationToken token)
    {
        string file = RundownPath(Path);
        using var session = new TraceEventSession(_sessionName + "-Rundown", file) { BufferSizeMB = 256 };
        var scope = new TraceEventProviderOptions { ProcessIDFilter = [ProcessId] };
        // The runtime lists methods before modules. Were the methods cut short, no module would have a name either,
        // so the modules are asked for first and the methods (the long part) after.
        session.EnableProvider(ClrRundownTraceEventParser.ProviderGuid, TraceEventLevel.Verbose, (ulong)(ClrRundownTraceEventParser.Keywords.Loader | ClrRundownTraceEventParser.Keywords.ForceEndRundown), scope);
        Thread.Sleep(300);
        // NGen without SupressNGen: the framework's precompiled methods are listed too. Nothing else names them, since no symbol files are read.
        session.EnableProvider(ClrRundownTraceEventParser.ProviderGuid, TraceEventLevel.Verbose,
            (ulong)(ClrRundownTraceEventParser.Keywords.Jit | ClrRundownTraceEventParser.Keywords.NGen | ClrRundownTraceEventParser.Keywords.ForceEndRundown), scope);
        var clock = Stopwatch.StartNew();
        long length = Length(session, file), start = length;
        var quietSince = clock.Elapsed;
        while (clock.Elapsed < RundownTimeout && !token.IsCancellationRequested)
        {
            Thread.Sleep(250);
            long now = Length(session, file);
            if (now > length)
            {
                length = now;
                quietSince = clock.Elapsed;
                continue;
            }
            var quiet = clock.Elapsed - quietSince;
            // Once something arrived, a second of silence is the end of it. A runtime that says nothing at all gets longer.
            if (length > start ? quiet >= TimeSpan.FromSeconds(1) : quiet >= RundownSilence) break;
        }
        if (clock.Elapsed >= RundownTimeout) _error = "The runtime did not finish describing its methods in time; some frames may have no name.";
        session.Stop(noThrow: true);
    }

    private static long Length(TraceEventSession session, string file)
    {
        // Windows writes a buffer when it is full. Flushing writes what there is, so the file's length follows the runtime.
        try
        {
            session.Flush();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Makes one file of the recording and the runtime's description of its methods. Merging also writes into the
    /// file what its images are, their versions among it, which is how the runtime is named by its release; so a
    /// recording with nothing to merge with, of a program that had ended, goes through it too. Side by side the two
    /// files read the same, so a merge that fails costs tidiness and the release only.
    /// </summary>
    private void Merge()
    {
        string rundown = RundownPath(Path), merged = Path + ".merged";
        bool described = File.Exists(rundown);
        try
        {
            TraceEventSession.Merge(described ? [Path, rundown] : [Path], merged);
            File.Move(merged, Path, overwrite: true);
            if (described) File.Delete(rundown);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            try
            {
                File.Delete(merged);
            }
            catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
        }
    }

    private void Release()
    {
        try
        {
            _session.Stop(noThrow: true);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        _session.Dispose();
        _process.Dispose();
    }

    private static TraceEventSession Open(string sessionName, string path, TraceRecordingOptions options, IReadOnlyList<Microsoft.Diagnostics.NETCore.Client.EventPipeProvider> providers, TraceEventProviderOptions scope)
    {
        TraceEventSession? session = null;
        try
        {
            session = new TraceEventSession(sessionName, path) { BufferSizeMB = Math.Clamp(options.BufferMegabytes, 64, 1024) };
            // The kernel's part of the session comes first. Images, processes and threads are what makes an address a module and a thread id a process.
            var kernel = KernelTraceEventParser.Keywords.ImageLoad | KernelTraceEventParser.Keywords.Process | KernelTraceEventParser.Keywords.Thread;
            var stacks = KernelTraceEventParser.Keywords.None;
            if (options.SampleCpu)
            {
                stacks = KernelTraceEventParser.Keywords.Profile | KernelTraceEventParser.Keywords.ContextSwitch;
                // Which thread wakes a waiting one, without a stack: it tells a wait for a thread to end from a wait for a lock.
                kernel |= stacks | KernelTraceEventParser.Keywords.Dispatcher;
            }
            session.EnableKernelProvider(kernel, stacks);
            // Allocation samples are verbose events of the runtime.
            session.EnableProvider(ClrTraceEventParser.ProviderGuid, options.Allocations ? TraceEventLevel.Verbose : TraceEventLevel.Informational, RuntimeKeywords, scope);
            if (options.Spans) session.EnableProvider(ActivityProvider, TraceEventLevel.Verbose, 0x3, WithStacks(scope, new Dictionary<string, string> { ["FilterAndPayloadSpecs"] = ActivitySpec }));
            foreach (var provider in providers)
            {
                if (provider.Name.Equals(ClrTraceEventParser.ProviderName, StringComparison.OrdinalIgnoreCase) || provider.Name.Equals(ActivityProvider, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"The provider {provider.Name} is one this profiler already records.");
                session.EnableProvider(provider.Name, (TraceEventLevel)(int)provider.EventLevel, unchecked((ulong)provider.Keywords), WithStacks(scope, provider.Arguments));
            }
            return session;
        }
        catch (Exception ex)
        {
            if (session is not null) Abandon(session, path);
            if (ex is UnauthorizedAccessException) throw new InvalidOperationException(NeedsAdministrator, ex);
            if (ex is COMException or System.ComponentModel.Win32Exception or IOException) throw new InvalidOperationException("Windows did not start event tracing: " + ex.Message, ex);
            throw;
        }
    }

    /// <summary>Events of the application's own providers are logged with the stack that raised them, as they are for modern .NET.</summary>
    private static TraceEventProviderOptions WithStacks(TraceEventProviderOptions scope, IDictionary<string, string>? arguments)
    {
        var options = scope.Clone();
        options.StacksEnabled = true;
        foreach (var (key, value) in arguments ?? new Dictionary<string, string>()) options.AddArgument(key, value);
        return options;
    }

    private static void Abandon(TraceEventSession session, string path)
    {
        try
        {
            session.Stop(noThrow: true);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        session.Dispose();
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A tracing session belongs to Windows, not to the process that started it: it keeps writing after that process
    /// is killed. Each session is named after its owner, so the next recording stops those whose owner is gone.
    /// </summary>
    private static void StopOrphans()
    {
        try
        {
            string self;
            using (var current = Process.GetCurrentProcess()) self = current.ProcessName;
            foreach (string name in TraceEventSession.GetActiveSessionNames())
            {
                if (!name.StartsWith(SessionPrefix, StringComparison.Ordinal)) continue;
                string owner = name[SessionPrefix.Length..];
                int dash = owner.IndexOf('-');
                if (dash <= 0 || !int.TryParse(owner.AsSpan(0, dash), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || IsRunning(id, self)) continue;
                using var orphan = TraceEventSession.GetActiveSession(name);
                orphan?.Stop(noThrow: true);
            }
        }
        // Tidying up must not be what keeps a recording from starting.
        catch (Exception ex) when (ex is COMException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException) { }
    }

    private static bool IsRunning(int processId, string name)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (IsGone(ex))
        {
            return false;
        }
    }

    /// <summary>The desktop runtime publishes no counters, so a recording shows signs of life with what Windows knows about the process.</summary>
    private IReadOnlyList<TraceCounterValue> Counters()
    {
        lock (_counterGate)
        {
            try
            {
                _process.Refresh();
                if (_process.HasExited) return [];
                var cpu = _process.TotalProcessorTime;
                var now = _clock.Elapsed;
                double elapsed = (now - _lastCpuAt).TotalMilliseconds;
                double usage = elapsed <= 0 ? 0 : Math.Clamp((cpu - _lastCpu).TotalMilliseconds / elapsed / Environment.ProcessorCount * 100, 0, 100);
                // Asked twice within a moment, the second answer would be a ratio of two tiny numbers.
                if (elapsed >= 200) (_lastCpu, _lastCpuAt) = (cpu, now);
                return
                [
                    new("cpu-usage", "CPU Usage", "%", Math.Round(usage, 1)),
                    new("working-set", "Working Set", "MB", Math.Round(_process.WorkingSet64 / 1048576.0, 1)),
                    new("thread-count", "Threads", "", _process.Threads.Count),
                    new("handle-count", "Handles", "", _process.HandleCount),
                ];
            }
            catch (Exception ex) when (IsGone(ex))
            {
                return [];
            }
        }
    }

    private static bool IsGone(Exception ex) => ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException;

    internal static string RundownPath(string path) => System.IO.Path.ChangeExtension(path, ".clrRundown.etl");

    private static string FilePath(string directory, string processName)
    {
        string safe = string.Concat(processName.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));
        return System.IO.Path.Combine(System.IO.Path.GetFullPath(directory), $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.etl");
    }
}
