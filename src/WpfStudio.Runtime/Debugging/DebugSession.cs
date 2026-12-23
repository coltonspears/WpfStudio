using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Hosting;

namespace WpfStudio.Runtime.Debugging;

public sealed record DebugLaunchConfiguration(string Program, string WorkingDirectory, IReadOnlyList<string>? Arguments = null, IReadOnlyDictionary<string, string>? Environment = null);
/// <summary>A source breakpoint. Hit conditions and log messages are applied by the IDE, so they work with any adapter.</summary>
public sealed record SourceBreakpoint(string Path, int Line, string? Condition = null, bool Enabled = true, string? HitCondition = null, string? LogMessage = null);
public sealed record DebugEvent(string Name, JsonElement Body);
/// <summary>
/// How the adapter treats a program it launches. netcoredbg reads these from the launch request only: an attach always
/// keeps its defaults, which are Just My Code and step filtering on.
/// </summary>
public sealed record DebugLaunchOptions(bool JustMyCode = true, bool StepFiltering = true, bool StopAtEntry = false);

/// <summary>Owns one managed debug session; the adapter never runs inside the IDE process.</summary>
public sealed partial class DebugSession : IAsyncDisposable
{
    private Process? process;
    private DapTransport? transport;
    private Task? stderr;
    private TaskCompletionSource initialized = NewCompletion();
    private bool closeExpected;
    private bool ownsDebuggee;
    public string AdapterPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "debugger", "netcoredbg.exe");
    public bool IsActive => transport is not null;
    public bool CanDetach => IsActive && !ownsDebuggee;
    public int? AdapterProcessId { get { try { return process is { HasExited: false } adapter ? adapter.Id : null; } catch (InvalidOperationException) { return null; } } }
    public JsonElement Capabilities { get; private set; }
    public event Action<DebugEvent>? EventReceived;
    public event Action<string>? Output;
    /// <summary>
    /// When set, runs while the session starts, after the source breakpoints and in place of the plain exception request,
    /// before <c>configurationDone</c> lets the program run: what it sends applies from the program's first line. It runs
    /// on a pool thread, with <see cref="Capabilities"/> already read.
    /// </summary>
    public Func<CancellationToken, Task>? Configuring { get; set; }
    public event Action<string>? Error;
    private static TaskCompletionSource NewCompletion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task ConnectAsync(CancellationToken cancellationToken, bool isolateStartupHooks = false)
    {
        if (IsActive) throw new InvalidOperationException("Stop the active debugging session first.");
        if (!File.Exists(AdapterPath)) throw new FileNotFoundException("netcoredbg is not installed. Choose Install debugger in the Debugger pane, or run tools/Get-Debugger.ps1 and rebuild WpfStudio.", AdapterPath);
        closeExpected = false;
        initialized = NewCompletion();
        var start = ProcessLaunch.Create(AdapterPath, Path.GetDirectoryName(AdapterPath)!, ["--interpreter=vscode"]);
        start.RedirectStandardInput = true;
        process = new Process { StartInfo = start };
        if (isolateStartupHooks)
        {
            // netcoredbg appends inherited hooks to launch.env rather than replacing them.
            // LaunchAsync forwards the effective target value explicitly; the adapter must
            // inherit none so profile overrides/clears work and hooks are not run twice.
            foreach (var key in process.StartInfo.Environment.Keys.Where(key => key.Equals("DOTNET_STARTUP_HOOKS", StringComparison.OrdinalIgnoreCase)).ToArray())
                process.StartInfo.Environment.Remove(key);
        }
        process.Start();
        var currentProcess = process;
        stderr = Task.Run(async () => { while (await currentProcess.StandardError.ReadLineAsync() is { } line) Output?.Invoke(line + "\n"); });
        transport = new DapTransport(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        transport.EventReceived += OnEvent;
        transport.ConnectionClosed += ex => { if (!closeExpected) Error?.Invoke(ex.Message); };
        transport.Start();
        Capabilities = await RequestAsync("initialize", new { clientID = "wpfstudio", clientName = "WpfStudio", adapterID = "coreclr", pathFormat = "path", linesStartAt1 = true, columnsStartAt1 = true, supportsVariableType = true, supportsVariablePaging = true, supportsRunInTerminalRequest = false }, cancellationToken).ConfigureAwait(false);
    }

    public async Task LaunchAsync(DebugLaunchConfiguration configuration, IEnumerable<SourceBreakpoint> breakpoints, bool breakOnThrown = false, DebugLaunchOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (IsActive) throw new InvalidOperationException("Stop the active debugging session first.");
        options ??= new();
        ownsDebuggee = true;
        try
        {
            var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (configuration.Environment is { } configured)
                foreach (var pair in configured) environment[pair.Key] = pair.Value;
            if (!environment.TryGetValue("DOTNET_STARTUP_HOOKS", out var hooks))
                hooks = Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS");
            environment.Remove("DOTNET_STARTUP_HOOKS");
            if (hooks is not null) environment["DOTNET_STARTUP_HOOKS"] = hooks;
            await ConnectAsync(cancellationToken, isolateStartupHooks: true).ConfigureAwait(false);
            var launch = RequestAsync("launch", new { program = Path.GetFullPath(configuration.Program), cwd = configuration.WorkingDirectory, args = configuration.Arguments ?? [], env = environment, stopAtEntry = options.StopAtEntry, justMyCode = options.JustMyCode, enableStepFiltering = options.StepFiltering }, cancellationToken);
            await ConfigureWhileStartingAsync(launch, breakpoints, breakOnThrown, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await TearDownAsync(killProcessTree: true).ConfigureAwait(false);
            if (AdapterError(exception) is { } error && PrivilegeLevel.WhyNotStarted(error, configuration.Program) is { } reason) throw new InvalidOperationException(reason, exception);
            throw;
        }
    }

    public async Task AttachAsync(int processId, IEnumerable<SourceBreakpoint> breakpoints, bool breakOnThrown = false, CancellationToken cancellationToken = default)
    {
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
        if (IsActive) throw new InvalidOperationException("Stop the active debugging session first.");
        ownsDebuggee = false;
        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            var attach = RequestAsync("attach", new { processId }, cancellationToken);
            await ConfigureWhileStartingAsync(attach, breakpoints, breakOnThrown, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await TearDownAsync();
            // The adapter reports every refusal as a number, and one for a process it may not open is "invalid argument".
            if (AdapterError(exception) is not null && PrivilegeLevel.WhyOutOfReach(processId) is { } reason) throw new InvalidOperationException(reason, exception);
            throw;
        }
    }

    /// <summary>The Win32 error in an adapter's "Failed command 'launch' : 0x800702e4", or null when its answer has none.</summary>
    internal static int? AdapterError(Exception failure)
    {
        if (failure is not InvalidOperationException) return null;
        var code = AdapterErrorCode().Match(failure.Message);
        return code.Success ? int.Parse(code.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"\b0x8007([0-9a-f]{4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AdapterErrorCode();

    /// <summary>The adapter answers launch and attach only after configuration, so both run at once and neither may be abandoned.</summary>
    private async Task ConfigureWhileStartingAsync(Task start, IEnumerable<SourceBreakpoint> breakpoints, bool thrown, CancellationToken cancellationToken)
    {
        // An adapter that refuses the start may never send initialized, so configuration stops waiting the moment it does.
        using var configuring = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var configuration = ConfigureAsync(breakpoints, thrown, configuring.Token);
        if (await Task.WhenAny(configuration, start).ConfigureAwait(false) == start && start.IsFaulted) await configuring.CancelAsync().ConfigureAwait(false);
        try { await configuration.ConfigureAwait(false); }
        // A rejected start is why configuration never finished, and the reason worth showing.
        catch (Exception) when (start.IsFaulted) { await start.ConfigureAwait(false); throw; }
        catch (Exception) { start.Forget(); throw; } // Teardown ends the request, and nothing else would observe that.
        await start.ConfigureAwait(false);
    }

    private async Task ConfigureAsync(IEnumerable<SourceBreakpoint> breakpoints, bool thrown, CancellationToken cancellationToken)
    {
        await initialized.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        foreach (var group in breakpoints.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)) await SetBreakpointsAsync(group.Key, group, cancellationToken).ConfigureAwait(false);
        if (Configuring is { } configure) await configure(cancellationToken).ConfigureAwait(false);
        else await SetExceptionsAsync(thrown, cancellationToken).ConfigureAwait(false);
        await RequestAsync("configurationDone", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public Task<JsonElement> SetBreakpointsAsync(string path, IEnumerable<SourceBreakpoint> breakpoints, CancellationToken cancellationToken = default) =>
        RequestAsync("setBreakpoints", new { source = new { path = Path.GetFullPath(path) }, breakpoints = breakpoints.Where(x => x.Enabled).Select(x => new { line = x.Line, condition = x.Condition ?? "" }).ToArray(), sourceModified = false }, cancellationToken);
    public Task<JsonElement> SetExceptionsAsync(bool thrown, CancellationToken cancellationToken = default) => RequestAsync("setExceptionBreakpoints", new { filters = thrown ? new[] { "all", "user-unhandled" } : ["user-unhandled"] }, cancellationToken);
    public Task<JsonElement> RequestAsync(string command, object? arguments = null, CancellationToken cancellationToken = default) =>
        (transport ?? throw new InvalidOperationException("No active debugger session.")).RequestAsync(command, arguments, cancellationToken);
    public Task<JsonElement> ContinueAsync(int threadId, CancellationToken cancellationToken = default) => RequestAsync("continue", new { threadId }, cancellationToken);
    public Task<JsonElement> PauseAsync(int threadId, CancellationToken cancellationToken = default) => RequestAsync("pause", new { threadId }, cancellationToken);
    public Task<JsonElement> StepAsync(string command, int threadId, CancellationToken cancellationToken = default)
    {
        if (command is not ("next" or "stepIn" or "stepOut")) throw new ArgumentException("Unknown step command.", nameof(command));
        return RequestAsync(command, new { threadId }, cancellationToken);
    }
    private static readonly TimeSpan TeardownWait = TimeSpan.FromSeconds(3);

    public async Task StopAsync(bool? terminate = null, CancellationToken cancellationToken = default)
    {
        // The bundled netcoredbg rejects DisconnectDetach for StartLaunch but its DAP
        // handler still reports success. Closing the adapter afterward terminates the app.
        // Refuse before sending anything or entering teardown so both remain usable.
        if (terminate is false && IsActive && ownsDebuggee)
            throw new NotSupportedException("The bundled debugger cannot detach from an application it launched. The application and debugger remain active. Detach is available for attached processes; Stop ends a launched application.");
        var disconnectSucceeded = false;
        try
        {
            if (IsActive)
            {
                await RequestAsync("disconnect", new { terminateDebuggee = terminate ?? ownsDebuggee }, cancellationToken).ConfigureAwait(false);
                disconnectSucceeded = true;
            }
        }
        finally { await TearDownAsync(killProcessTree: ownsDebuggee && !disconnectSucceeded).ConfigureAwait(false); }
    }

    private void OnEvent(string name, JsonElement body)
    {
        if (name == "initialized") initialized.TrySetResult();
        // Set here, on the reader, because the adapter's stdout closes right after this while the UI's dispose is still queued.
        if (name is "terminated" or "exited") closeExpected = true;
        if (name == "output" && body.ValueKind == JsonValueKind.Object && body.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.String)
            Output?.Invoke(output.GetString() ?? "");
        EventReceived?.Invoke(new DebugEvent(name, body));
    }

    public async ValueTask DisposeAsync()
    {
        var disconnectSucceeded = false;
        try
        {
            if (transport is not null)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await RequestAsync("disconnect", new { terminateDebuggee = ownsDebuggee }, deadline.Token).ConfigureAwait(false);
                disconnectSucceeded = true;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // The adapter is ended below whatever its last request did.
        finally { await TearDownAsync(killProcessTree: ownsDebuggee && !disconnectSucceeded).ConfigureAwait(false); }
    }

    private async ValueTask TearDownAsync(bool killProcessTree = false)
    {
        closeExpected = true;
        var activeTransport = transport;
        transport = null;
        if (activeTransport is not null) await activeTransport.DisposeAsync().ConfigureAwait(false);
        var adapter = process;
        process = null;
        if (adapter is not null)
        {
            // The program being debugged is the adapter's child, and the next build writes that program's files.
            if (killProcessTree) await ProcessEnding.KillTreeAsync(adapter, TeardownWait).ConfigureAwait(false);
            else if (ProcessEnding.TryKill(adapter)) await ProcessEnding.WaitAsync(adapter, TeardownWait).ConfigureAwait(false);
            adapter.Dispose();
        }
        var stderrTask = stderr;
        stderr = null;
        if (stderrTask is not null)
        {
            try { await stderrTask.WaitAsync(TeardownWait).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or TimeoutException) { stderrTask.Forget(); }
        }
    }
}
