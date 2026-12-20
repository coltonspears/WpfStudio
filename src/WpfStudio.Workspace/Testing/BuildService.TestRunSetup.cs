using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace;

/// <summary>
/// What a test run needs to know about its project before it starts, and the run of a Microsoft.Testing.Platform project, which is its own
/// built application started with the arguments that platform takes.
/// </summary>
public sealed partial class BuildService
{
    // By project and configuration, with the times its files were written: a project is asked again only after one of them changed.
    private readonly ConcurrentDictionary<(string Path, string Configuration), (string Stamp, TestRunSetupProject Project)> _testProjects = new();

    /// <summary>
    /// How <paramref name="projectPath"/> runs its tests. Only its files are read unless they mention something that can switch
    /// Microsoft.Testing.Platform on, or <paramref name="evaluate"/> asks for its frameworks and settings file: MSBuild is asked then, which
    /// takes a second or two the first time. A solution, or a project MSBuild cannot evaluate, is taken to run with VSTest.
    /// </summary>
    public async Task<TestRunSetupProject> InspectTestProjectAsync(string projectPath, string configuration, bool evaluate, CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(projectPath);
        if (!path.EndsWith("proj", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return new(path, TestRunSetupRunner.VSTest, [], IsEvaluated: false);
        var globalJson = TestRunSetupProject.FindGlobalJson(path);
        var files = TestRunSetupProject.ImportedFiles(path).Concat(globalJson is null ? [] : [globalJson]).ToArray();
        var stamp = string.Join("|", files.Select(file => file + "@" + File.GetLastWriteTimeUtc(file).Ticks));
        var key = (path.ToUpperInvariant(), configuration);
        if (_testProjects.TryGetValue(key, out var known) && known.Stamp == stamp && (known.Project.IsEvaluated || !evaluate)) return known.Project;
        bool asks = globalJson is not null && TestRunSetupProject.AsksForTestingPlatform(await ReadAllTextOrEmptyAsync(globalJson, cancellationToken).ConfigureAwait(false));
        TestRunSetupProject project;
        if (!evaluate && !asks && !await AnyHintAsync(files.Where(file => file != globalJson), cancellationToken).ConfigureAwait(false))
            project = new(path, TestRunSetupRunner.VSTest, [], IsEvaluated: false);
        else
        {
            try
            {
                project = await EvaluateTestProjectAsync(path, configuration, asks, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException or IOException)
            {
                // MSBuild says what is wrong when the run builds or starts it.
                project = new(path, TestRunSetupRunner.VSTest, [], IsEvaluated: false);
            }
        }
        _testProjects[key] = (stamp, project);
        return project;
    }

    private static async Task<bool> AnyHintAsync(IEnumerable<string> files, CancellationToken cancellationToken)
    {
        foreach (var file in files) if (TestRunSetupProject.HasPlatformHints(await ReadAllTextOrEmptyAsync(file, cancellationToken).ConfigureAwait(false))) return true;
        return false;
    }

    private static async Task<string> ReadAllTextOrEmptyAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static async Task<TestRunSetupProject> EvaluateTestProjectAsync(string path, string configuration, bool globalJsonAsks, CancellationToken cancellationToken)
    {
        var (properties, packages) = await EvaluatePropertiesAsync(path, configuration, null, TestRunSetupProject.Properties, cancellationToken).ConfigureAwait(false);
        var frameworks = TestRunSetupProject.FrameworksOf(properties);
        // The outer evaluation of a project with several frameworks leaves the test platform's properties to the inner ones.
        if (string.IsNullOrEmpty(properties.GetValueOrDefault("TargetFramework")) && frameworks.Count > 0)
            (properties, packages) = await EvaluatePropertiesAsync(path, configuration, frameworks[0], TestRunSetupProject.Properties, cancellationToken).ConfigureAwait(false);
        var (runner, reason) = TestRunSetupProject.Detect(properties, packages, globalJsonAsks);
        var settings = properties.GetValueOrDefault("RunSettingsFilePath") is { Length: > 0 } file ? Path.GetFullPath(file, Path.GetDirectoryName(path)!) : null;
        return new(path, runner, frameworks, settings, reason);
    }

    private static async Task<(Dictionary<string, string> Properties, IReadOnlyList<string> Packages)> EvaluatePropertiesAsync(string path, string configuration, string? framework,
        IEnumerable<string> properties, CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "msbuild", path, "-nologo", $"-p:Configuration={configuration}", "-getProperty:" + string.Join(',', properties), "-getItem:PackageReference" };
        if (framework is not null) arguments.Add($"-p:TargetFramework={framework}");
        var result = await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(Path.GetDirectoryName(path)!, [.. arguments]), cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new InvalidOperationException($"MSBuild could not evaluate {Path.GetFileName(path)}: {result.Error} {result.Output}".Trim());
        return TestRunSetupProject.ReadEvaluation(result.Output);
    }

    /// <summary>
    /// The report option a Microsoft.Testing.Platform application takes, by the extensions built beside it: the platform's own TRX report, or
    /// xUnit.net's. Null when it has neither and writes no results file.
    /// </summary>
    internal static string? TestingPlatformReportOption(IEnumerable<string> files)
    {
        var names = files.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Contains("Microsoft.Testing.Extensions.TrxReport.dll") ? "--report-trx" : names.Contains("xunit.v3.core.dll") ? "--report-xunit-trx" : null;
    }

    /// <summary>
    /// The arguments for a Microsoft.Testing.Platform application, after the path of its assembly. The filter is the VSTest filter, which
    /// MSTest, NUnit and xUnit.net v3 all read from <c>--filter</c>; no MSBuild stands between, so it is passed as it is. xUnit.net v3 reads no
    /// settings file. Without a settings file in the setup, the project's own <c>RunSettingsFilePath</c> is passed, which <c>dotnet test</c> reads
    /// through MSBuild but an application started on its own does not.
    /// </summary>
    internal static IEnumerable<string> CreateTestingPlatformArguments(TestRunRequest request, string reportOption, string resultsDirectory, TestRunSetupProject? project = null)
    {
        yield return "--results-directory";
        yield return resultsDirectory;
        yield return reportOption;
        // A filter that matches nothing ends the run with code 8, which is no error here.
        yield return "--ignore-exit-code";
        yield return "8";
        yield return "--no-ansi";
        yield return "--no-progress";
        if ((request.Setup?.SettingsFile is { Length: > 0 } chosen ? chosen : project?.RunSettingsFile) is { Length: > 0 } settings && reportOption != "--report-xunit-trx")
        {
            yield return "--settings";
            yield return settings;
        }
        if (request.Filter is { } filter)
        {
            yield return "--filter";
            yield return filter;
        }
        foreach (var argument in request.Setup?.ExtraArgumentList ?? []) yield return argument;
    }

    /// <summary>The processes that run a Microsoft.Testing.Platform project: its application, once for each framework that is to run.</summary>
    private static async Task<IReadOnlyList<ProcessStartInfo>> CreateTestingPlatformStartsAsync(TestRunRequest request, TestRunSetupProject project, string resultsDirectory,
        BuildOutput output, CancellationToken cancellationToken)
    {
        IReadOnlyList<string?> frameworks = request.Setup?.Framework is { Length: > 0 } chosen && project.Frameworks.Contains(chosen, StringComparer.OrdinalIgnoreCase) ? [chosen]
            : project.Frameworks.Count > 0 ? [.. project.Frameworks] : [null];
        var starts = new List<ProcessStartInfo>();
        foreach (var framework in frameworks)
        {
            var (properties, _) = await EvaluatePropertiesAsync(project.Path, request.Configuration, framework, ["TargetPath", "TargetFramework"], cancellationToken).ConfigureAwait(false);
            var program = properties.GetValueOrDefault("TargetPath");
            if (string.IsNullOrEmpty(program) || !File.Exists(program))
                throw new FileNotFoundException($"{Path.GetFileNameWithoutExtension(project.Path)} has not been built for {request.Configuration}{(framework is null ? "" : " " + framework)}. Build it, then run its tests again.", program);
            var folder = Path.GetDirectoryName(program)!;
            if (TestingPlatformReportOption(Directory.EnumerateFiles(folder, "*.dll")) is not { } report)
            {
                output.Info($"{Path.GetFileNameWithoutExtension(project.Path)} writes no results file, so WpfStudio cannot read what its tests did. Add the Microsoft.Testing.Extensions.TrxReport package to it, or run it from the terminal.");
                return [];
            }
            // The tests find the files that were copied beside them, as they do under dotnet test.
            starts.Add(ProcessRunner.DotNet(folder, [program, .. CreateTestingPlatformArguments(request, report, resultsDirectory, project)]));
        }
        return starts;
    }
}
