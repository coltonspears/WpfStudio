using System.Xml;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Coverage;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace;

public sealed partial class BuildService
{
    /// <summary><paramref name="progress"/> is called on the threads that read the run's output, in the order of its lines.</summary>
    public async Task<TestRunResult> RunTestsAsync(TestRunRequest request, Action<TestRunEvent>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(request.Path);
        if (!File.Exists(path)) throw new FileNotFoundException("Test project does not exist.", path);
        var directory = Path.GetDirectoryName(path)!;
        var written = Path.Combine(Path.GetTempPath(), "WpfStudio-Tests-" + Guid.NewGuid().ToString("N"));
        // The collector depends on the project's packages; one that cannot collect leaves a run without coverage, and says why.
        var coverage = request.Coverage is { Collector: CoverageCollector.Automatic } ? await Task.Run(() => CoverageCollectors.Choose(path), cancellationToken).ConfigureAwait(false)
            : request.Coverage is { } options ? new CoverageChoice(options.Collector) : null;
        try
        {
            var start = ProcessRunner.DotNet(directory, CreateTestArguments(request with { Path = path, Coverage = coverage?.Collector is { } collector ? new(collector) : null }, written).ToArray());
            // The lines that report a test are only read in English.
            start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            if (request.Debug)
            {
                start.Environment["VSTEST_HOST_DEBUG"] = "1";
                // Without this the test host stops in its own code as soon as a debugger is there.
                start.Environment["VSTEST_DEBUG_NOBP"] = "1";
            }
            var output = new BuildOutput(progress is null ? null : new TestOutput(progress), directory);
            var result = await RunProcessAsync(start, output, cancellationToken).ConfigureAwait(false);
            var files = Directory.Exists(written) ? Directory.GetFiles(written, "*.trx", SearchOption.AllDirectories) : [];
            var results = await Task.Run(() => Merge(files.Select(ReadResults)), CancellationToken.None).ConfigureAwait(false);
            // Read before the folder is deleted. Each test project and framework writes a report of its own.
            var reports = coverage?.Collector is null || !Directory.Exists(written) ? [] : await Task.Run(() => ReadCoverage(written), CancellationToken.None).ConfigureAwait(false);
            return new(result.ExitCode, result.Cancelled, files.Length > 0, results, coverage is null ? null : new(coverage, reports));
        }
        finally
        {
            try { if (Directory.Exists(written)) Directory.Delete(written, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Left in the temporary folder.
        }
    }

    internal static IEnumerable<string> CreateTestArguments(TestRunRequest request, string resultsDirectory)
    {
        yield return "test";
        yield return request.Path;
        yield return "--no-build";
        yield return "--nologo";
        yield return "--configuration";
        yield return request.Configuration;
        // One project and one framework after another: tests that share a file or a port would fail each other, and a debugger attaches to one host.
        yield return "-m:1";
        yield return "-p:TestTfmsInParallel=false";
        // A prefix and not a name, because each project and framework writes a file of its own.
        yield return "--logger";
        yield return "trx;LogFilePrefix=results";
        yield return "--logger";
        yield return "console;verbosity=normal";
        if (request.Coverage is { Collector: not CoverageCollector.Automatic } coverage)
        {
            yield return "--collect";
            yield return CoverageCollectors.CollectArgument(coverage.Collector);
        }
        yield return "--results-directory";
        yield return resultsDirectory;
        if (request.Filter is not { } filter) yield break;
        yield return "--filter";
        yield return filter;
    }

    private static IReadOnlyList<CoberturaReport> ReadCoverage(string directory)
    {
        var reports = new List<CoberturaReport>();
        foreach (var path in Directory.GetFiles(directory, "*.cobertura.xml", SearchOption.AllDirectories))
        {
            try { reports.Add(CoberturaReader.Read(path)); }
            catch (Exception exception) when (exception is IOException or XmlException or UnauthorizedAccessException) { } // A report cut short by a cancelled run.
        }
        return reports;
    }

    private static IReadOnlyList<TestResult> ReadResults(string path)
    {
        try { using var stream = File.OpenRead(path); return TrxReader.Read(stream); }
        catch (Exception exception) when (exception is IOException or XmlException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The results of a project that targets several frameworks come in a file for each, with every test in all of them. The worst of
    /// those is the one that counts. Two cases in one file can have the same title, because long arguments are cut short in it, and both stay.
    /// </summary>
    internal static IReadOnlyList<TestResult> Merge(IEnumerable<IReadOnlyList<TestResult>> files) => files
        .SelectMany(file => file.GroupBy(result => (result.ClassName, result.Method, result.Case)).SelectMany(same => same.Select((result, index) => (Key: (same.Key, index), Result: result))))
        .GroupBy(item => item.Key, item => item.Result).Select(same => same.MaxBy(result => result.Outcome)!).ToArray();

    private sealed class TestOutput(Action<TestRunEvent> progress) : IProgress<BuildOutputEvent>
    {
        private int _waiting;
        public void Report(BuildOutputEvent value)
        {
            var waiting = TestOutputLine.ParseWaitingHost(value.Text);
            // The host is announced twice.
            if (waiting is not null && Interlocked.Exchange(ref _waiting, waiting.ProcessId) == waiting.ProcessId) waiting = null;
            progress(new(value.Text, value.IsError, TestOutputLine.ParseResult(value.Text), waiting));
        }
    }
}
