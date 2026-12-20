using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace WpfStudio.Core.Scratchpad;

/// <summary>Whether the SDK in a folder can run a single C# file, and what to tell the user when it cannot.</summary>
public sealed record ScratchpadSdkCheck(bool CanRun, string? Version, string Message);

/// <summary>
/// How a scratchpad run ended. <see cref="BuildTime"/> is known only when the SDK printed the line that ends its build; a run
/// that the SDK compiled through its quick path, or did not need to compile, has <see cref="BuildTime"/> null and only
/// <see cref="Elapsed"/>. <see cref="ExitCode"/> is null when the run was stopped or could not start.
/// </summary>
public sealed record ScratchpadRunResult(int? ExitCode, bool Cancelled, bool BuildFailed, TimeSpan Elapsed, TimeSpan? BuildTime,
    IReadOnlyList<ScratchpadDiagnostic> Diagnostics, IReadOnlyList<ScratchpadStackFrame> Frames)
{
    public TimeSpan? RunTime => BuildTime is { } build && !BuildFailed ? Elapsed - build : null;
}

/// <summary>Receives a run's output as it arrives. Calls come from a background thread, one at a time and in order.</summary>
public interface IScratchpadRunListener
{
    /// <summary><paramref name="buildTime"/> is how long the build took, when the SDK's output said where it ended.</summary>
    void PhaseChanged(ScratchpadPhase phase, TimeSpan? buildTime);
    void Line(string text, bool isError);
}

/// <summary>Runs scratchpads. The IDE's view model takes this so tests can stand in for the SDK.</summary>
public interface IScratchpadRunner
{
    /// <summary>Checks once per runner (per session) that the SDK can run a file; a failed check is asked again next time.</summary>
    Task<ScratchpadSdkCheck> CheckSdkAsync(string directory, CancellationToken cancellationToken);
    /// <summary>Runs <paramref name="file"/> until it exits or <paramref name="cancellationToken"/> stops it with its whole process tree.</summary>
    Task<ScratchpadRunResult> RunAsync(string file, IScratchpadRunListener listener, CancellationToken cancellationToken);
}

/// <summary>
/// <c>dotnet run -v:m --file &lt;file&gt;</c> in the file's folder, with English SDK messages, no logo or telemetry notice, UTF-8
/// output and a closed input. Minimal verbosity makes the SDK print the line that ends a full build, which is how
/// "Building" is told from "Running"; the program's own output is passed on untouched.
/// </summary>
public sealed class ScratchpadRunner : IScratchpadRunner
{
    /// <summary>The first SDK that runs a single file (.NET 10 preview 4); a preview or release candidate after it is accepted.</summary>
    public const string MinimumSdk = "10.0.100-preview.4";
    /// <summary>Messages after this many are left out of the result (they all still reach the output).</summary>
    private const int MaxDiagnostics = 500;
    private Task<ScratchpadSdkCheck>? _sdk;
    private readonly Lock _sdkGate = new();

    /// <summary>The dotnet host to start; "dotnet" from the PATH unless set.</summary>
    public string DotNet { get; init; } = "dotnet";

    public async Task<ScratchpadSdkCheck> CheckSdkAsync(string directory, CancellationToken cancellationToken)
    {
        Task<ScratchpadSdkCheck> check;
        lock (_sdkGate) check = _sdk ??= ReadSdkAsync(directory);
        ScratchpadSdkCheck result;
        try
        {
            result = await check.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            lock (_sdkGate) if (ReferenceEquals(_sdk, check)) _sdk = null;
            return new(false, null, "WpfStudio could not ask dotnet for its version: " + exception.Message);
        }
        // Only a usable SDK is remembered: after installing one, the next run should see it without a restart.
        if (!result.CanRun) lock (_sdkGate) if (ReferenceEquals(_sdk, check)) _sdk = null;
        return result;
    }

    private async Task<ScratchpadSdkCheck> ReadSdkAsync(string directory)
    {
        try
        {
            var start = Start(directory, "--version");
            var (exitCode, output, error) = await ScratchpadProcess.CaptureAsync(start, CancellationToken.None).ConfigureAwait(false);
            return ReadSdkVersion(exitCode, output + error);
        }
        catch (Win32Exception exception)
        {
            return new(false, null, "WpfStudio could not start dotnet (" + exception.Message + "). Install the .NET 10 SDK or later from https://dot.net to run scratchpads.");
        }
    }

    /// <summary>Reads the output of <c>dotnet --version</c>.</summary>
    public static ScratchpadSdkCheck ReadSdkVersion(int exitCode, string output)
    {
        var version = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.Length > 0 && char.IsAsciiDigit(line[0]));
        if (exitCode != 0 || version is null)
            return new(false, null, "No .NET SDK was found. Install the .NET 10 SDK or later from https://dot.net to run scratchpads." +
                (output.Trim().Length == 0 ? "" : " dotnet said: " + FirstLine(output)));
        if (!Packages.PackageVersions.IsAtLeast(version, MinimumSdk))
            return new(false, version, $"Scratchpads need the .NET 10 SDK or later, which can run a single C# file. dotnet here is SDK {version}; install a newer SDK from https://dot.net (a global.json can also select an older one).");
        return new(true, version, "");
    }

    public async Task<ScratchpadRunResult> RunAsync(string file, IScratchpadRunListener listener, CancellationToken cancellationToken)
    {
        file = Path.GetFullPath(file);
        var start = Start(Path.GetDirectoryName(file)!, "run", "-v:m", "--file", file);
        start.RedirectStandardInput = true;
        var state = new RunState(file, listener);
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
        // Console.ReadLine gets the end of input at once, rather than waiting for a keyboard that is not there.
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException) { }
        state.Begin();
        var output = ReadLinesAsync(process.StandardOutput, line => state.Add(line, false));
        var error = ReadLinesAsync(process.StandardError, line => state.Add(line, true));
        using (cancellationToken.Register(() => ScratchpadProcess.Kill(process)))
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            var readers = Task.WhenAll(output, error);
            // A program can leave a process behind that holds the output open after dotnet has exited; Stop still ends the run.
            try
            {
                await readers.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Task.WhenAny(readers, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)).ConfigureAwait(false);
            }
        }
        return state.Finish(cancellationToken.IsCancellationRequested ? null : process.ExitCode, cancellationToken.IsCancellationRequested);
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string> line)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } text) line(text);
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private ProcessStartInfo Start(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo(DotNet)
        {
            WorkingDirectory = directory, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        ScratchpadProcess.Prepare(start);
        return start;
    }

    private static string FirstLine(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";

    /// <summary>The phase, timings and findings of one run, updated under a lock as lines arrive from both streams.</summary>
    private sealed class RunState(string file, IScratchpadRunListener listener)
    {
        private readonly Lock _gate = new();
        private readonly Stopwatch _clock = new();
        private readonly List<ScratchpadDiagnostic> _diagnostics = [];
        private readonly HashSet<ScratchpadDiagnostic> _known = [];
        private readonly List<ScratchpadStackFrame> _frames = [];
        private ScratchpadPhase _phase = ScratchpadPhase.Building;
        private TimeSpan? _buildTime;
        private bool _buildFailed;

        public void Begin()
        {
            _clock.Start();
            lock (_gate) listener.PhaseChanged(ScratchpadPhase.Building, null);
        }

        public void Add(string line, bool isError)
        {
            lock (_gate)
            {
                if (_phase == ScratchpadPhase.Finished) return;
                if (_phase == ScratchpadPhase.Building)
                {
                    if (ScratchpadOutput.IsBuildEnd(line, file))
                    {
                        listener.Line(line, isError);
                        _buildTime = _clock.Elapsed;
                        Enter(ScratchpadPhase.Running);
                        return;
                    }
                    if (ScratchpadOutput.IsBuildLine(line))
                    {
                        if (line.StartsWith("The build failed.", StringComparison.Ordinal)) _buildFailed = true;
                        if (ScratchpadOutput.ParseDiagnostic(line) is { } diagnostic && _diagnostics.Count < MaxDiagnostics && _known.Add(diagnostic)) _diagnostics.Add(diagnostic);
                        listener.Line(line, isError);
                        return;
                    }
                    // The program's first output: the SDK compiled it through its quick path, or had nothing to build.
                    Enter(ScratchpadPhase.Running);
                }
                if (ScratchpadOutput.ParseFrame(line) is { } frame && ScratchpadOutput.SamePath(frame.Path, file) && _frames.Count < 100) _frames.Add(frame);
                listener.Line(line, isError);
            }
        }

        private void Enter(ScratchpadPhase phase)
        {
            _phase = phase;
            listener.PhaseChanged(phase, _buildTime);
        }

        public ScratchpadRunResult Finish(int? exitCode, bool cancelled)
        {
            lock (_gate)
            {
                _clock.Stop();
                // Errors without the closing sentence (a restore that failed, say) still mean nothing ran.
                var failed = _buildFailed || (_phase == ScratchpadPhase.Building && exitCode is not 0 && _diagnostics.Any(diagnostic => diagnostic.IsError));
                Enter(ScratchpadPhase.Finished);
                return new(exitCode, cancelled, failed, _clock.Elapsed, _buildTime, _diagnostics.ToArray(), _frames.ToArray());
            }
        }
    }
}

/// <summary>Starting and stopping the SDK's processes the way every scratchpad command does.</summary>
internal static class ScratchpadProcess
{
    /// <summary>English messages (the parser reads them), no first-run text, and none of the IDE's own MSBuild paths.</summary>
    public static void Prepare(ProcessStartInfo start)
    {
        foreach (var name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildExtensionsPath32", "MSBuildExtensionsPath64", "MSBuildToolsPath", "MSBuildBinPath", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR" })
            start.Environment.Remove(name);
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["MSBUILDTERMINALLOGGER"] = "off";
    }

    public static async Task<(int ExitCode, string Output, string Error)> CaptureAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + start.FileName + ".");
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using (cancellationToken.Register(() => Kill(process)))
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            var text = await output.ConfigureAwait(false);
            var errorText = await error.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return (process.ExitCode, text, errorText);
        }
    }

    public static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        catch (NotSupportedException) { }
    }
}
