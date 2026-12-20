using System.Diagnostics;
using System.Xml;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Coverage;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace;

public sealed partial class BuildService
{
    /// <summary>
    /// <paramref name="progress"/> is called on the threads that read the run's output, in the order of its lines. The request's setup
    /// adds a settings file, a framework and arguments to the command, and its variables to the test process's environment, whose values
    /// are neither on the command line nor in the output.
    /// </summary>
    public async Task<TestRunResult> RunTestsAsync(TestRunRequest request, Action<TestRunEvent>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(request.Path);
        if (!File.Exists(path)) throw new FileNotFoundException("Test project does not exist.", path);
        if (request.Setup?.SettingsFile is { Length: > 0 } settings && !File.Exists(settings))
            throw new FileNotFoundException($"The settings file {Path.GetFileName(settings)} chosen in Run setup does not exist any more. Choose another one, or None.", settings);
        var directory = Path.GetDirectoryName(path)!;
        var written = Path.Combine(Path.GetTempPath(), "WpfStudio-Tests-" + Guid.NewGuid().ToString("N"));
        var output = new BuildOutput(progress is null ? null : new TestOutput(progress, request.Setup?.Variables ?? []), directory);
        var project = request.Project ?? await InspectTestProjectAsync(path, request.Configuration, evaluate: request.Setup?.Framework is { Length: > 0 }, cancellationToken).ConfigureAwait(false);
        if (project.Runner == TestRunSetupRunner.Unsupported)
        {
            output.Info($"{Path.GetFileNameWithoutExtension(path)}: {project.Note}.");
            return new(0, false, false, []);
        }
        bool platform = project.Runner == TestRunSetupRunner.TestingPlatform;
        if (platform && request.Coverage is not null) output.Info($"Coverage is not measured for {Path.GetFileNameWithoutExtension(path)}, which uses Microsoft.Testing.Platform. Its tests run without it.");
        // The collector depends on the project's packages; one that cannot collect leaves a run without coverage, and says why.
        var coverage = platform ? null : request.Coverage is { Collector: CoverageCollector.Automatic } ? await Task.Run(() => CoverageCollectors.Choose(path), cancellationToken).ConfigureAwait(false)
            : request.Coverage is { } options ? new CoverageChoice(options.Collector) : null;
        try
        {
            var run = request with { Path = path, Coverage = coverage?.Collector is { } collector ? new(collector) : null };
            if (request.Setup?.Framework is { Length: > 0 } framework && FrameworkFor(run, project) is null)
                output.Info($"{Path.GetFileNameWithoutExtension(path)} does not target {framework}, so its tests run for each framework it targets.");
            IReadOnlyList<ProcessStartInfo> starts = platform ? await CreateTestingPlatformStartsAsync(run, project, written, output, cancellationToken).ConfigureAwait(false)
                : [ProcessRunner.DotNet(directory, CreateTestArguments(run, written, project).ToArray())];
            if (platform && request.Setup?.SettingsFile is { Length: > 0 } && starts.Count > 0 && starts[0].ArgumentList.Contains("--report-xunit-trx"))
                output.Info("xUnit.net v3 reads no .runsettings file, so the settings file chosen in Run setup is not passed to it.");
            var result = new BuildResult(0, false, []);
            foreach (var start in starts)
            {
                // The lines that report a test are only read in English.
                start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
                if (request.Debug)
                {
                    start.Environment["VSTEST_HOST_DEBUG"] = "1";
                    // Without this the test host stops in its own code as soon as a debugger is there.
                    start.Environment["VSTEST_DEBUG_NOBP"] = "1";
                    start.Environment["TESTINGPLATFORM_WAIT_ATTACH_DEBUGGER"] = "1";
                }
                // In the environment of the process and not on its command line, where other programs and logs could read them.
                foreach (var variable in request.Setup?.Variables ?? []) start.Environment[variable.Name] = variable.Value;
                output.Info(TestRunSetupCommand.Describe(start, request.Setup));
                var one = await RunProcessAsync(start, output, cancellationToken).ConfigureAwait(false);
                if (result.ExitCode == 0 || one.Cancelled) result = one;
                if (one.Cancelled) break;
            }
            var files = Directory.Exists(written) ? Directory.GetFiles(written, "*.trx", SearchOption.AllDirectories) : [];
            var results = await Task.Run(() => Merge(files.Select(ReadResults)), CancellationToken.None).ConfigureAwait(false);
            // Read before the folder is deleted. Each test project and framework writes a report of its own.
            var reports = coverage?.Collector is null || !Directory.Exists(written) ? [] : await Task.Run(() => ReadCoverage(written), CancellationToken.None).ConfigureAwait(false);
            return new(result.ExitCode, result.Cancelled, files.Length > 0, results, coverage is null ? null : new(coverage, reports));
        }
        finally
        {
            try
            {
                if (Directory.Exists(written)) Directory.Delete(written, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Left in the temporary folder.
        }
    }

    /// <summary>The framework a run of <paramref name="project"/> is narrowed to: the setup's, unless the project is known not to target it.</summary>
    private static string? FrameworkFor(TestRunRequest request, TestRunSetupProject? project) =>
        request.Setup?.Framework is not { Length: > 0 } framework ? null
        // A solution holds projects for other frameworks, which dotnet test would fail for.
        : !request.Path.EndsWith("proj", StringComparison.OrdinalIgnoreCase) ? null
        : project is null || project.Frameworks.Count == 0 || project.Frameworks.Contains(framework, StringComparer.OrdinalIgnoreCase) ? framework : null;

    internal static IEnumerable<string> CreateTestArguments(TestRunRequest request, string resultsDirectory, TestRunSetupProject? project = null)
    {
        yield return "test";
        yield return request.Path;
        yield return "--no-build";
        yield return "--nologo";
        yield return "--configuration";
        yield return request.Configuration;
        if (FrameworkFor(request, project) is { } framework)
        {
            yield return "--framework";
            yield return framework;
        }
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
        if (request.Setup?.SettingsFile is { Length: > 0 } settings)
        {
            yield return "--settings";
            yield return settings;
        }
        yield return "--results-directory";
        yield return resultsDirectory;
        if (request.Filter is { } filter)
        {
            yield return "--filter";
            // dotnet test hands the filter to MSBuild as a property, which splits it at commas and semicolons and stops at quotes.
            yield return TestFilter.ForMSBuild(filter);
        }
        foreach (var argument in request.Setup?.ExtraArgumentList ?? []) yield return argument;
    }

    private static IReadOnlyList<CoberturaReport> ReadCoverage(string directory)
    {
        var reports = new List<CoberturaReport>();
        foreach (var path in Directory.GetFiles(directory, "*.cobertura.xml", SearchOption.AllDirectories))
        {
            try
            {
                reports.Add(CoberturaReader.Read(path));
            }
            catch (Exception exception) when (exception is IOException or XmlException or UnauthorizedAccessException) { } // A report cut short by a cancelled run.
        }
        return reports;
    }

    private static IReadOnlyList<TestResult> ReadResults(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return TrxReader.Read(stream);
        }
        catch (Exception exception) when (exception is IOException or XmlException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The results of a project that targets several frameworks come in a file for each, with every test in all of them. The worst of
    /// those is the one that counts. Two cases in one file can have the same title, because long arguments are cut short in it, and both stay.
    /// </summary>
    internal static IReadOnlyList<TestResult> Merge(IEnumerable<IReadOnlyList<TestResult>> files) => files
        .SelectMany(file => file.GroupBy(result => (result.ClassName, result.Method, result.Case)).SelectMany(same => same.Select((result, index) => (Key: (same.Key, index), Result: result))))
        .GroupBy(item => item.Key, item => item.Result).Select(same => same.MaxBy(result => result.Outcome)!).ToArray();

    /// <summary>
    /// The run's lines, with the values of the setup's variables of six characters or more hidden: a test that prints one, or fails
    /// showing it, does not put it in Output.
    /// </summary>
    private sealed class TestOutput(Action<TestRunEvent> progress, IReadOnlyList<TestRunSetupVariable> variables) : IProgress<BuildOutputEvent>
    {
        private int _waiting;

        public void Report(BuildOutputEvent value)
        {
            var waiting = TestOutputLine.ParseWaitingHost(value.Text);
            // The host is announced twice.
            if (waiting is not null && Interlocked.Exchange(ref _waiting, waiting.ProcessId) == waiting.ProcessId) waiting = null;
            progress(new(TestRunSetupCommand.Conceal(value.Text, variables, shortest: 6), value.IsError, TestOutputLine.ParseResult(value.Text), waiting));
        }
    }
}
