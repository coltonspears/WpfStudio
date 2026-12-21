using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Workspace.Benchmarks;

/// <summary>A started benchmark process, behind an interface so that tests can stand in for it.</summary>
public interface IBenchmarkProcess : IDisposable
{
    /// <summary>Completes with the exit code once the process has ended and its output has been read to the end.</summary>
    Task<int> Completion { get; }

    /// <summary>Ends the process and every process it started.</summary>
    void Kill();
}

/// <summary>Starts the process of a run, handing each line it prints to <c>line</c> (on a pool thread).</summary>
public interface IBenchmarkProcessStarter
{
    IBenchmarkProcess Start(ProcessStartInfo start, Action<string> line);
}

/// <summary>What to run: which benchmarks of which project, how long to measure them and whether to count allocations.</summary>
/// <param name="SolutionDirectory">The folder of the open solution; the run's files go to <c>.wpfstudio/benchmarks/runs</c> in it.</param>
/// <param name="Filters">BenchmarkDotNet's --filter patterns, at least one.</param>
/// <param name="Baselines">The --filter names of the baseline methods ([Benchmark(Baseline = true)]), for the Ratio column.</param>
/// <param name="RunId">The id the run should have, from <see cref="BenchmarkCommandLine.RunId"/>, so that it is known before the run starts; another is chosen when its folder is taken.</param>
public sealed record BenchmarkRunRequest(string ProjectPath, string SolutionDirectory, IReadOnlyList<string> Filters, BenchmarkJob Job = BenchmarkJob.Short, bool Memory = true,
    IReadOnlyList<string>? Baselines = null, string? RunId = null);

/// <summary>How a run went: the record the history keeps, where its files are and what was wrong.</summary>
/// <param name="CommandLine">The command as it was run, to show and to copy.</param>
/// <param name="OutputTail">The last lines it printed, for those that did not watch them come.</param>
/// <param name="DebuggerAttached">BenchmarkDotNet's report says a debugger was attached to the measured process.</param>
public sealed record BenchmarkRunOutcome(BenchmarkRunRecord Run, string ArtifactsDirectory, string CommandLine, IReadOnlyList<string> ReportFiles, bool DebuggerAttached,
    IReadOnlyList<string> OutputTail)
{
    /// <summary>Why the run measured nothing, or what else is worth knowing about it; null when all went well.</summary>
    public string? Problem => Run.Note;
}

/// <summary>Runs benchmarks; one run at a time.</summary>
public interface IBenchmarkRunner
{
    /// <summary>True while a run is going.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Runs the request's benchmarks with <c>dotnet run -c Release</c>, handing each line of output to <paramref name="line"/> as it comes
    /// (on a pool thread), and reads BenchmarkDotNet's JSON report when it ends. Cancelling ends the process and its children and
    /// returns a cancelled run. Throws <see cref="InvalidOperationException"/> when a run is already going.
    /// </summary>
    Task<BenchmarkRunOutcome> RunAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken);
}

/// <summary>
/// Runs BenchmarkDotNet through <c>dotnet run</c> in Release, with the switches its <c>BenchmarkSwitcher</c> reads: the filter, the job,
/// the memory diagnoser, the JSON exporter and an artifacts folder of the run's own under <c>.wpfstudio/benchmarks/runs</c>, which a
/// <c>.gitignore</c> keeps out of the repository. The last <see cref="KeptRunFolders"/> run folders are kept; the history keeps the numbers.
/// </summary>
public sealed partial class BenchmarkRunner(IBenchmarkProcessStarter? starter = null, TimeProvider? time = null) : IBenchmarkRunner
{
    /// <summary>The run folders kept in the solution's <c>.wpfstudio/benchmarks/runs</c>; older ones are deleted after a run.</summary>
    public const int KeptRunFolders = 20;
    /// <summary>The lines of output an outcome keeps.</summary>
    public const int TailLines = 60;

    private readonly IBenchmarkProcessStarter _starter = starter ?? new BenchmarkProcessStarter();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private int _running;

    public bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <summary>The folder of a solution's benchmark runs.</summary>
    public static string RunsDirectory(string solutionDirectory) => Path.Combine(solutionDirectory, ".wpfstudio", "benchmarks", "runs");

    public async Task<BenchmarkRunOutcome> RunAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Filters.Count == 0) throw new ArgumentException("Say which benchmarks to run.", nameof(request));
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("Benchmarks are already running. Wait for them to finish, or cancel them.");
        try { return await RunOnceAsync(request, line, cancellationToken).ConfigureAwait(false); }
        finally { Volatile.Write(ref _running, 0); }
    }

    private async Task<BenchmarkRunOutcome> RunOnceAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken)
    {
        var startedAt = _time.GetLocalNow();
        var runs = RunsDirectory(request.SolutionDirectory);
        var id = request.RunId is { } wanted && RunFolder().IsMatch(wanted) && !Directory.Exists(Path.Combine(runs, wanted))
            ? wanted
            : BenchmarkCommandLine.RunId(startedAt, name => Directory.Exists(Path.Combine(runs, name)));
        var artifacts = Path.Combine(runs, id);
        var arguments = BenchmarkCommandLine.Arguments(request.ProjectPath, request.Filters, request.Job, request.Memory, artifacts);
        var commandLine = BenchmarkCommandLine.Display(arguments);
        var tail = new Queue<string>();
        void Report(string value)
        {
            lock (tail)
            {
                tail.Enqueue(value);
                if (tail.Count > TailLines) tail.Dequeue();
            }
            line?.Invoke(value);
        }
        string[] Tail() { lock (tail) return [.. tail]; }
        BenchmarkRunOutcome Outcome(bool cancelled, int? exitCode, IReadOnlyList<BenchmarkResult> results, string? note, IReadOnlyList<string> files, bool debugger, string? runtime = null, string? version = null) =>
            new(new BenchmarkRunRecord(id, startedAt, request.ProjectPath, request.Filters, request.Job, request.Memory, _time.GetLocalNow() - startedAt, cancelled, exitCode, results,
                Note: note, Runtime: runtime, BenchmarkDotNetVersion: version), artifacts, commandLine, files, debugger, Tail());

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            Directory.CreateDirectory(artifacts);
            KeepOutOfRepository(Path.GetDirectoryName(runs)!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Outcome(false, null, [], $"The run's folder {artifacts} could not be made: {exception.Message}", [], false);
        }

        var directory = Path.GetDirectoryName(request.ProjectPath) is { Length: > 0 } folder && Directory.Exists(folder) ? folder : request.SolutionDirectory;
        var start = ProcessRunner.DotNet(directory, [.. arguments]);
        // The output is read as English, and the console logger writes lines a pane can show.
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["MSBUILDTERMINALLOGGER"] = "off";
        Report("> " + commandLine);
        IBenchmarkProcess process;
        try { process = _starter.Start(start, Report); }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return Outcome(false, null, [], "dotnet could not be started: " + exception.Message, [], false);
        }

        bool cancelled = false;
        int? exitCode;
        using (process)
        {
            using var registration = cancellationToken.Register(process.Kill);
            exitCode = await process.Completion.ConfigureAwait(false);
            cancelled = cancellationToken.IsCancellationRequested;
        }
        Prune(runs, id);
        if (cancelled) return Outcome(true, null, [], "The run was cancelled.", [], false);

        var files = BenchmarkReportReader.Find(artifacts);
        var report = BenchmarkReportReader.ReadFiles(files);
        var baselines = request.Baselines ?? [];
        var results = baselines.Count == 0 ? report.Results : BenchmarkReportReader.WithRatios(report.Results, result => BenchmarkFilter.MatchesAny(baselines, result.FilterName));
        var notes = new List<string>();
        if (files.Count == 0)
            notes.Add(exitCode == 0
                ? "No report was written. The program must pass its arguments to BenchmarkDotNet, as BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args) does, so that --filter, --job and --artifacts reach it."
                : $"The run ended with exit code {exitCode} before BenchmarkDotNet wrote a report. The end of its output says why.");
        else if (results.Count == 0) notes.Add("No benchmark matched the filter.");
        else if (exitCode != 0) notes.Add($"The run ended with exit code {exitCode}; some benchmarks may have failed. The end of its output says why.");
        if (report.DebuggerAttached) notes.Add("A debugger was attached while the benchmarks were measured, so their times are not to be trusted.");
        notes.AddRange(report.Problems);
        return Outcome(false, exitCode, results, notes.Count == 0 ? null : string.Join(" ", notes), files, report.DebuggerAttached, report.Runtime, report.BenchmarkDotNetVersion);
    }

    /// <summary>Writes a <c>.gitignore</c> that ignores everything in the benchmarks folder, unless there is one.</summary>
    private static void KeepOutOfRepository(string benchmarksDirectory)
    {
        var ignore = Path.Combine(benchmarksDirectory, ".gitignore");
        if (!File.Exists(ignore)) File.WriteAllText(ignore, "# Benchmark runs of WpfStudio: they belong to this machine.\n*\n");
    }

    /// <summary>Deletes the oldest run folders beyond <see cref="KeptRunFolders"/>; only folders named as runs are, and never the current one.</summary>
    internal static void Prune(string runsDirectory, string current, int keep = KeptRunFolders)
    {
        try
        {
            var folders = Directory.GetDirectories(runsDirectory).Where(path => RunFolder().IsMatch(Path.GetFileName(path)))
                .OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal).ToArray();
            foreach (var old in folders.Skip(keep).Where(path => !string.Equals(Path.GetFileName(path), current, StringComparison.Ordinal)))
            {
                try { Directory.Delete(old, recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* A file still open is left for the next run. */ }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* Nothing to prune. */ }
    }

    [GeneratedRegex(@"^\d{8}-\d{6}(-\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex RunFolder();
}

/// <summary>Starts dotnet with its input closed, reads both output streams line by line, and ends the whole process tree when asked.</summary>
public sealed class BenchmarkProcessStarter : IBenchmarkProcessStarter
{
    public IBenchmarkProcess Start(ProcessStartInfo start, Action<string> line)
    {
        ArgumentNullException.ThrowIfNull(start);
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("dotnet did not start.");
        }
        catch
        {
            process.Dispose();
            throw;
        }
        // Nothing is typed into a run: a program that asks which benchmarks to run reads the end of its input and stops asking.
        process.StandardInput.Close();
        return new Running(process, line);
    }

    private sealed class Running : IBenchmarkProcess
    {
        private readonly Process _process;
        private readonly CancellationTokenSource _stop = new();
        private readonly ProcessCancellation _cancellation;

        public Running(Process process, Action<string> line)
        {
            _process = process;
            _cancellation = new ProcessCancellation(process, _stop.Token);
            Completion = WaitAsync(line);
        }

        public Task<int> Completion { get; }

        public void Kill() => _stop.Cancel();

        public void Dispose()
        {
            _cancellation.Dispose();
            _process.Dispose();
            _stop.Dispose();
        }

        private async Task<int> WaitAsync(Action<string> line)
        {
            // Killing the process ends these streams; cancelling the read instead would lose the last lines.
            async Task PumpAsync(StreamReader reader)
            {
                await foreach (var value in BoundedLineReader.ReadLinesAsync(reader, CancellationToken.None).ConfigureAwait(false)) line(value);
            }
            var output = PumpAsync(_process.StandardOutput);
            var error = PumpAsync(_process.StandardError);
            try
            {
                await _process.WaitForExitAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The benchmarks run as programs of their own, which hold the project's output until they have ended.
                await _cancellation.EndAsync().ConfigureAwait(false);
            }
            await Task.WhenAll(output, error).ConfigureAwait(false);
            return _stop.IsCancellationRequested ? -1 : _process.ExitCode;
        }
    }
}
