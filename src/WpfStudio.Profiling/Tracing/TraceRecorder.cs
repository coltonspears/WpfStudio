using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// One recording of a modern .NET process: an EventPipe session streamed into a <c>.nettrace</c> file. The target keeps
/// running when recording stops; a process this recorder started is the user's from then on.
/// <see cref="EtwTraceRecorder"/> records .NET Framework processes, which have no such connection.
/// </summary>
internal sealed class TraceRecorder : ITraceRecording
{
    private const string SampleProfiler = "Microsoft-DotNETCore-SampleProfiler";
    private const string RuntimeProvider = "Microsoft-Windows-DotNETRuntime";
    private const string ActivityProvider = "Microsoft-Diagnostics-DiagnosticSource";
    private const string CounterProvider = "System.Runtime";
    // GC, Loader, Jit, NGen, Contention, Exception, Threading and Stack: what the views are built from.
    private const long RuntimeKeywords = 0x1 | 0x8 | 0x10 | 0x20 | 0x4000 | 0x8000 | 0x10000 | 0x40000000;
    private const string ActivitySpec = "[AS]*:-TraceId;SpanId;ParentSpanId;Id;ParentId;Kind;DisplayName;OperationName;StartTimeTicks=StartTimeUtc.Ticks;DurationTicks=Duration.Ticks;Status;StatusDescription;Tags=TagObjects.*Enumerate";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan AbandonTimeout = TimeSpan.FromSeconds(10);
    private readonly EventPipeSession _session;
    private readonly DiagnosticsClientConnector? _connector;
    private readonly Process? _process;
    private readonly CountingStream _file;
    private readonly Task _copy;
    private readonly TimeProvider _time;
    private readonly long _startedAt;
    private readonly LiveCounters? _live;
    private string? _error;
    private int _stopped;

    private TraceRecorder(string path, int processId, string processName, EventPipeSession session, DiagnosticsClientConnector? connector, Process? process, LiveCounters? live, TimeProvider time)
    {
        Path = path;
        ProcessId = processId;
        ProcessName = processName;
        _session = session;
        _connector = connector;
        _process = process;
        _live = live;
        _time = time;
        _startedAt = time.GetTimestamp();
        StartedAt = time.GetUtcNow();
        _file = new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16, FileOptions.Asynchronous));
        _copy = Task.Run(CopyAsync);
    }

    public string Id { get; } = Guid.NewGuid().ToString("N")[..12];
    public string Path { get; }
    public int ProcessId { get; }
    public string ProcessName { get; }
    public DateTimeOffset StartedAt { get; }
    public IReadOnlyList<string> Files => [Path];
    public bool TargetExited => _copy.IsCompleted && Volatile.Read(ref _stopped) == 0;

    public TraceRecordingStatus Status() => new(Id, ProcessId, ProcessName, StartedAt, _time.GetElapsedTime(_startedAt).TotalSeconds, _file.Written, TargetExited, Path,
        _live?.Snapshot() ?? [], _error);

    public static async Task<TraceRecorder> StartAsync(TraceRecordingRequest request, CancellationToken token, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var options = request.Options ?? new();
        var configuration = new EventPipeSessionConfiguration(Providers(options), Math.Clamp(options.BufferMegabytes, 16, 2048), requestRundown: true, requestStackwalk: true);
        if (string.IsNullOrWhiteSpace(request.OutputDirectory)) throw new ArgumentException("Choose a folder for the recording.");
        Directory.CreateDirectory(request.OutputDirectory);
        if (request.Launch is { } launch) return await LaunchAsync(request.OutputDirectory, launch, configuration, time, token).ConfigureAwait(false);
        int processId = request.ProcessId ?? throw new ArgumentException("Choose a process to record, or a program to start.");
        if (processId == Environment.ProcessId) throw new InvalidOperationException("The profiler cannot record itself.");
        string name;
        try
        {
            using var target = Process.GetProcessById(processId);
            name = target.ProcessName;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException($"Process {processId} is not running.");
        }
        if (!DiagnosticsClient.GetPublishedProcesses().Contains(processId))
            throw new InvalidOperationException($"{name} ({processId}) does not accept a diagnostics connection, and has no .NET Framework runtime in it either. Recording needs a .NET process of the same user: .NET 5 or later (DOTNET_EnableDiagnostics=0 turns its connection off), or .NET Framework 4 or later.");
        var client = new DiagnosticsClient(processId);
        var session = await StartSessionAsync(client, configuration, name, token).ConfigureAwait(false);
        return new(FilePath(request.OutputDirectory, name, time), processId, name, session, null, null, await LiveCounters.TryStartAsync(client, token).ConfigureAwait(false), time);
    }

    public async Task<string> StopAsync(CancellationToken token)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            if (_live is not null) await _live.DisposeAsync().ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(StopTimeout);
            // Stopping makes the runtime describe every method it compiled, which is what gives frames their names. A
            // target that has ended already did that on its way out, and is not there to answer: asking it would wait
            // out the whole timeout for a reply that cannot come.
            if (!_copy.IsCompleted)
            {
                try
                {
                    await _session.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsGone(ex)) { }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    _error = "The runtime did not finish describing its methods in time; some frames may have no name.";
                }
            }
            try
            {
                await _copy.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                _error ??= "The end of the recording did not arrive in time.";
            }
        }
        await ReleaseAsync().ConfigureAwait(false);
        return Path;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            if (_live is not null) await _live.DisposeAsync().ConfigureAwait(false);
            // Abandoning a recording must not wait on the target: the file is about to be deleted, so a few seconds for
            // the runtime to take the session down is all it gets.
            if (!_copy.IsCompleted)
            {
                using var timeout = new CancellationTokenSource(AbandonTimeout);
                try
                {
                    await _session.StopAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsGone(ex) || ex is OperationCanceledException) { }
            }
        }
        await ReleaseAsync().ConfigureAwait(false);
    }

    private static bool IsGone(Exception ex) => ex is ServerNotAvailableException or IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException or TimeoutException;

    private async Task ReleaseAsync()
    {
        _session.Dispose();
        try
        {
            await _copy.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException) { }
        await _file.DisposeAsync().ConfigureAwait(false);
        if (_connector is not null) await _connector.DisposeAsync().ConfigureAwait(false);
        _process?.Dispose();
    }

    private async Task CopyAsync()
    {
        try
        {
            await _session.EventStream.CopyToAsync(_file).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or EndOfStreamException or OperationCanceledException)
        {
            // The stream ends this way when the target is killed. What was written is still a trace.
            if (ex is IOException && Volatile.Read(ref _stopped) == 0) _error = "Recording ended: " + ex.Message;
        }
        try
        {
            await _file.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    private static async Task<TraceRecorder> LaunchAsync(string directory, TraceLaunchRequest launch, EventPipeSessionConfiguration configuration, TimeProvider time, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(launch.FileName)) throw new ArgumentException("Choose a program to start.");
        // The runtime connects to this port before it runs any managed code and waits there, so the recording covers startup.
        string port = OperatingSystem.IsWindows() ? "wpfstudio-trace-" + Guid.NewGuid().ToString("N") : System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wpfstudio-trace-" + Guid.NewGuid().ToString("N")[..16] + ".sock");
        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(token);
        connecting.CancelAfter(ConnectTimeout);
        var listen = DiagnosticsClientConnector.FromDiagnosticPort(port + ",listen", connecting.Token);
        var start = new ProcessStartInfo(launch.FileName) { WorkingDirectory = launch.WorkingDirectory ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(launch.FileName)) ?? "" };
        foreach (string argument in launch.Arguments ?? []) start.ArgumentList.Add(argument);
        foreach (var (key, value) in launch.Environment ?? new Dictionary<string, string>()) start.Environment[key] = value;
        start.Environment["DOTNET_DiagnosticPorts"] = port;
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("The program did not start.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or DirectoryNotFoundException)
        {
            await connecting.CancelAsync().ConfigureAwait(false);
            await Observe(listen).ConfigureAwait(false);
            throw new InvalidOperationException($"Could not start {launch.FileName}: {ex.Message}", ex);
        }
        DiagnosticsClientConnector connector;
        try
        {
            var exited = process.WaitForExitAsync(connecting.Token);
            if (await Task.WhenAny(listen, exited).ConfigureAwait(false) != listen)
            {
                await connecting.CancelAsync().ConfigureAwait(false);
                await Observe(listen).ConfigureAwait(false);
                throw new InvalidOperationException($"{System.IO.Path.GetFileName(launch.FileName)} ended before its runtime connected (exit code {process.ExitCode}). Startup recording needs a .NET 5 or later program, or the .exe of a .NET Framework one.");
            }
            connector = await listen.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Abandon(process);
            throw new InvalidOperationException($"{System.IO.Path.GetFileName(launch.FileName)} started, but no .NET runtime connected within {ConnectTimeout.TotalSeconds:N0} seconds. Startup recording needs a .NET 5 or later program, or the .exe of a .NET Framework one.");
        }
        catch (Exception)
        {
            Abandon(process);
            throw;
        }
        try
        {
            // A managed .dll runs inside the dotnet host, whose name says nothing about which program this is.
            string name = process.ProcessName;
            if (name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) && launch.Arguments is [{ } assembly, ..] && assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                name = System.IO.Path.GetFileNameWithoutExtension(assembly);
            var session = await StartSessionAsync(connector.Instance, configuration, name, token).ConfigureAwait(false);
            var recorder = new TraceRecorder(FilePath(directory, name, time), process.Id, name, session, connector, process, await LiveCounters.TryStartAsync(connector.Instance, token).ConfigureAwait(false), time);
            connector.Instance.ResumeRuntime();
            return recorder;
        }
        catch (Exception)
        {
            // The runtime is still suspended at its port: nothing of the program has run, and nothing will.
            Abandon(process);
            await connector.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<EventPipeSession> StartSessionAsync(DiagnosticsClient client, EventPipeSessionConfiguration configuration, string name, CancellationToken token)
    {
        try
        {
            return await client.StartEventPipeSessionAsync(configuration, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ServerNotAvailableException or ServerErrorException or UnsupportedCommandException or IOException or TimeoutException)
        {
            throw new InvalidOperationException($"Could not start recording {name}: {ex.Message}", ex);
        }
    }

    private static async Task Observe(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException) { }
    }

    private static void Abandon(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        process.Dispose();
    }

    private static string FilePath(string directory, string processName, TimeProvider time)
    {
        string safe = string.Concat(processName.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));
        return System.IO.Path.Combine(System.IO.Path.GetFullPath(directory), $"{safe}-{time.GetLocalNow():yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.nettrace");
    }

    internal static List<EventPipeProvider> Providers(TraceRecordingOptions options)
    {
        var providers = new List<EventPipeProvider>();
        if (options.SampleCpu) providers.Add(new(SampleProfiler, EventLevel.Informational));
        // Allocation samples and the start of each compilation are verbose events of the runtime.
        providers.Add(new(RuntimeProvider, options.Allocations ? EventLevel.Verbose : EventLevel.Informational, RuntimeKeywords));
        providers.Add(new(CounterProvider, EventLevel.Informational, 0, new Dictionary<string, string> { ["EventCounterIntervalSec"] = "1" }));
        if (options.Spans) providers.Add(new(ActivityProvider, EventLevel.Verbose, 0x3, new Dictionary<string, string> { ["FilterAndPayloadSpecs"] = ActivitySpec }));
        foreach (string text in options.Providers ?? [])
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var provider = ParseProvider(text.Trim());
            if (providers.Any(p => p.Name.Equals(provider.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"The provider {provider.Name} is listed twice, or is one this profiler already records.");
            providers.Add(provider);
        }
        return providers;
    }

    /// <summary>Parses <c>Name[:Keywords[:Level[:key=value;key=value]]]</c>, the form dotnet-trace takes.</summary>
    internal static EventPipeProvider ParseProvider(string text)
    {
        string[] parts = text.Split(':', 4);
        string name = parts[0].Trim();
        if (name.Length == 0 || name.Any(char.IsWhiteSpace)) throw new ArgumentException($"'{text}' is not a provider. Write Name[:Keywords[:Level[:key=value;...]]], for example MyCompany-Orders:0xF:5.");
        long keywords = -1;
        if (parts.Length > 1 && parts[1].Trim() is { Length: > 0 } flags)
        {
            string hex = flags.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? flags[2..] : flags;
            if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong parsed)) throw new ArgumentException($"'{flags}' in '{text}' is not a hexadecimal keyword mask.");
            keywords = unchecked((long)parsed);
        }
        var level = EventLevel.Verbose;
        if (parts.Length > 2 && parts[2].Trim() is { Length: > 0 } levelText)
        {
            if (int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number is >= 0 and <= 5) level = (EventLevel)number;
            else if (char.IsAsciiDigit(levelText[0]) || levelText[0] == '-' || !Enum.TryParse(levelText, ignoreCase: true, out level)) throw new ArgumentException($"'{levelText}' in '{text}' is not a level. Use 0 to 5, or LogAlways, Critical, Error, Warning, Informational or Verbose.");
        }
        Dictionary<string, string>? arguments = null;
        if (parts.Length > 3)
            foreach (string pair in parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = pair.IndexOf('=');
                if (equals <= 0) throw new ArgumentException($"'{pair}' in '{text}' is not key=value.");
                (arguments ??= [])[pair[..equals].Trim()] = pair[(equals + 1)..].Trim();
            }
        return new(name, level, keywords, arguments);
    }

    /// <summary>A second, tiny session that only carries the runtime's counters, read as they arrive so a recording shows signs of life.</summary>
    private sealed class LiveCounters : IAsyncDisposable
    {
        private readonly EventPipeSession _session;
        private readonly Task _pump;
        private readonly ConcurrentDictionary<string, TraceCounterValue> _values = new(StringComparer.Ordinal);

        private LiveCounters(EventPipeSession session)
        {
            _session = session;
            _pump = Task.Factory.StartNew(Pump, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public static async Task<LiveCounters?> TryStartAsync(DiagnosticsClient client, CancellationToken token)
        {
            try
            {
                var provider = new EventPipeProvider(CounterProvider, EventLevel.Informational, 0, new Dictionary<string, string> { ["EventCounterIntervalSec"] = "1" });
                return new(await client.StartEventPipeSessionAsync(new EventPipeSessionConfiguration([provider], 16, requestRundown: false, requestStackwalk: false), token).ConfigureAwait(false));
            }
            // The recording is what matters; a target that refuses a second session just shows no live numbers.
            catch (Exception ex) when (ex is ServerNotAvailableException or ServerErrorException or UnsupportedCommandException or IOException or TimeoutException)
            {
                return null;
            }
        }

        public IReadOnlyList<TraceCounterValue> Snapshot() => [.. _values.Values.OrderBy(v => v.Name, StringComparer.Ordinal)];

        private void Pump()
        {
            try
            {
                using var source = new EventPipeEventSource(_session.EventStream);
                source.Dynamic.All += data =>
                {
                    if (data.EventName != "EventCounters" || data.PayloadValue(0) is not IDictionary<string, object> outer) return;
                    if (!outer.TryGetValue("Payload", out var inner) || inner is not IDictionary<string, object> payload || !payload.TryGetValue("Name", out var name) || name is null) return;
                    bool sum = payload.TryGetValue("CounterType", out var type) && type?.ToString() == "Sum";
                    if (!payload.TryGetValue(sum ? "Increment" : "Mean", out var raw) || raw is null) return;
                    string display = payload.TryGetValue("DisplayName", out var d) && d?.ToString() is { Length: > 0 } text ? text : name.ToString()!;
                    string unit = payload.TryGetValue("DisplayUnits", out var u) ? u?.ToString() ?? "" : "";
                    _values[name.ToString()!] = new(name.ToString()!, display, sum ? (unit.Length == 0 ? "per second" : unit + " per second") : unit, Convert.ToDouble(raw, CultureInfo.InvariantCulture));
                };
                source.Process();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or EndOfStreamException or InvalidOperationException or FormatException or InvalidCastException or NullReferenceException) { }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                _session.Stop();
            }
            catch (Exception ex) when (ex is ServerNotAvailableException or IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException or TimeoutException) { }
            try
            {
                await _pump.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (TimeoutException) { }
            _session.Dispose();
        }
    }

    private sealed class CountingStream(FileStream inner) : Stream
    {
        private long _written;
        public long Written => Interlocked.Read(ref _written);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Interlocked.Add(ref _written, count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _written, buffer.Length);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
