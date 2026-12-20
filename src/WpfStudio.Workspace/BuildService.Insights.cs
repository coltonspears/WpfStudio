using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;

namespace WpfStudio.Workspace;

/// <summary>
/// Timed builds: the same build as always, run through the same path, with one file logger added that writes MSBuild's
/// performance summary. A build gets it only inside <see cref="TimeNextBuild"/>; every other build runs unchanged.
/// </summary>
public sealed partial class BuildService
{
    private static readonly AsyncLocal<BuildInsightCapture?> s_insightCapture = new();
    private static readonly AsyncLocal<Func<ProcessStartInfo, Action<string, bool>, CancellationToken, Task<int>>?> s_substitute = new();

    /// <summary>
    /// Times the next build started on this asynchronous flow, until the returned capture is disposed: its MSBuild
    /// process gets the logger of <see cref="BuildInsightLogging"/>, writing to <paramref name="logPath"/>. Whatever
    /// calls the build in between (the shell's own Build command, with its scope, saving and output) stays as it is.
    /// </summary>
    public static BuildInsightCapture TimeNextBuild(string logPath)
    {
        var capture = new BuildInsightCapture(logPath, s_insightCapture.Value);
        s_insightCapture.Value = capture;
        return capture;
    }

    /// <summary>
    /// For tests: every build, test or launch process started on this asynchronous flow, until disposed, runs
    /// <paramref name="run"/> in its place. It receives the start information as the real process would, a callback for
    /// each line of output (and whether it went to standard error), and the cancellation; it returns the exit code.
    /// </summary>
    public static IDisposable SubstituteProcesses(Func<ProcessStartInfo, Action<string, bool>, CancellationToken, Task<int>> run)
    {
        var previous = s_substitute.Value;
        s_substitute.Value = run;
        return new BuildInsightRestore(() => s_substitute.Value = previous);
    }

    /// <summary>
    /// Called for every process <see cref="RunProcessAsync"/> starts. Adds the timing logger to the first one of an open
    /// capture, and returns the substitute to run instead, if a test set one.
    /// </summary>
    private static Func<ProcessStartInfo, Action<string, bool>, CancellationToken, Task<int>>? PrepareProcess(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        if (s_insightCapture.Value is { } capture && capture.Begin(cancellationToken))
        {
            foreach (var argument in BuildInsightLogging.Arguments(capture.LogPath)) start.ArgumentList.Add(argument);
            foreach (var variable in BuildInsightLogging.Environment) start.Environment[variable.Key] = variable.Value;
        }
        return s_substitute.Value;
    }

    private static async Task<BuildResult> RunSubstituteAsync(Func<ProcessStartInfo, Action<string, bool>, CancellationToken, Task<int>> run, ProcessStartInfo start, BuildOutput output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return new BuildResult(await run(start, output.Report, cancellationToken).ConfigureAwait(false), false, output.Diagnostics);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new BuildResult(-1, true, output.Diagnostics);
        }
    }

    /// <summary>Gives the flow back the capture it had before <paramref name="capture"/>.</summary>
    internal static void EndCapture(BuildInsightCapture capture, BuildInsightCapture? outer)
    {
        if (ReferenceEquals(s_insightCapture.Value, capture)) s_insightCapture.Value = outer;
    }

    private sealed class BuildInsightRestore(Action restore) : IDisposable
    {
        private Action? _restore = restore;
        public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke();
    }
}

/// <summary>
/// One timed build: where its log goes, whether its MSBuild process started, and whether it was cancelled. Disposing it
/// ends the timing, so that work the build left running in the background (a model refresh, say) is never timed.
/// </summary>
public sealed class BuildInsightCapture : IDisposable
{
    private readonly BuildInsightCapture? _outer;
    private CancellationToken _cancellation;
    private int _started, _closed;

    internal BuildInsightCapture(string logPath, BuildInsightCapture? outer)
    {
        LogPath = logPath;
        _outer = outer;
    }

    public string LogPath { get; }
    /// <summary>The build's MSBuild process was started with the timing logger.</summary>
    public bool Started => Volatile.Read(ref _started) == 1;
    /// <summary>The build's cancellation was requested: the user stopped it.</summary>
    public bool Cancelled => Started && _cancellation.IsCancellationRequested;

    internal bool Begin(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _closed) == 1 || Interlocked.Exchange(ref _started, 1) == 1) return false;
        _cancellation = cancellationToken;
        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;
        BuildService.EndCapture(this, _outer);
    }
}
