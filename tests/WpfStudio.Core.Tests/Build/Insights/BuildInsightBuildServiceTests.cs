using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;
using WpfStudio.Workspace;

namespace WpfStudio.Core.Tests.Build.Insights;

/// <summary>How BuildService adds the timing logger: to a timed build's process only, and to nothing else.</summary>
public sealed class BuildInsightBuildServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-BuildInsightTests-" + Guid.NewGuid().ToString("N"), "With spaces");

    public void Dispose()
    {
        var parent = Path.GetDirectoryName(_root)!;
        if (Directory.Exists(parent)) Directory.Delete(parent, recursive: true);
    }

    private async Task<string> ProjectAsync()
    {
        Directory.CreateDirectory(_root);
        var project = Path.Combine(_root, "App.csproj");
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(_root, "Program.cs"), "System.Console.WriteLine(1);\n");
        return project;
    }

    private sealed class Recorder
    {
        public List<(string[] Arguments, IDictionary<string, string?> Environment)> Starts { get; } = [];

        public Task<int> RunAsync(ProcessStartInfo start, Action<string, bool> line, CancellationToken cancellationToken)
        {
            Starts.Add(([.. start.ArgumentList], new Dictionary<string, string?>(start.Environment)));
            line("  App -> App.dll", false);
            return Task.FromResult(0);
        }
    }

    [Fact]
    public async Task ANormalBuildGetsExactlyItsUsualArgumentsAndEnvironment()
    {
        var project = await ProjectAsync();
        var recorder = new Recorder();
        using (BuildService.SubstituteProcesses(recorder.RunAsync))
            Assert.Equal(0, (await new BuildService().RunAsync(new BuildRequest(project))).ExitCode);

        var (arguments, environment) = Assert.Single(recorder.Starts);
        Assert.Equal(BuildService.CreateArguments(new BuildRequest(project)), arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("flp", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Environment.GetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE"), environment.TryGetValue("DOTNET_CLI_UI_LANGUAGE", out var language) ? language : null);
        Assert.Equal(Environment.GetEnvironmentVariable("VSLANG"), environment.TryGetValue("VSLANG", out var vslang) ? vslang : null);
    }

    [Fact]
    public async Task OnlyTheFirstBuildOfAnOpenCaptureIsTimed()
    {
        var project = await ProjectAsync();
        var log = Path.Combine(_root, "timing log.txt");
        var recorder = new Recorder();
        using (BuildService.SubstituteProcesses(recorder.RunAsync))
        {
            using (var capture = BuildService.TimeNextBuild(log))
            {
                Assert.False(capture.Started);
                await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Rebuild));
                Assert.True(capture.Started);
                Assert.False(capture.Cancelled);
                // Anything else the same operation starts, such as a model refresh, runs as it always does.
                await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Restore));
            }
            await new BuildService().RunAsync(new BuildRequest(project));
        }

        Assert.Equal(3, recorder.Starts.Count);
        Assert.Equal([.. BuildService.CreateArguments(new BuildRequest(project, BuildOperation.Rebuild)), .. BuildInsightLogging.Arguments(log)], recorder.Starts[0].Arguments);
        Assert.Equal(("en", "1033"), (recorder.Starts[0].Environment["DOTNET_CLI_UI_LANGUAGE"], recorder.Starts[0].Environment["VSLANG"]));
        Assert.Equal(BuildService.CreateArguments(new BuildRequest(project, BuildOperation.Restore)), recorder.Starts[1].Arguments);
        Assert.Equal(BuildService.CreateArguments(new BuildRequest(project)), recorder.Starts[2].Arguments);
    }

    [Fact]
    public async Task ACancelledTimedBuildSaysSo()
    {
        var project = await ProjectAsync();
        using var cancel = new CancellationTokenSource();
        using (BuildService.SubstituteProcesses(async (_, _, token) =>
        {
            await cancel.CancelAsync();
            token.ThrowIfCancellationRequested();
            return 0;
        }))
        using (var capture = BuildService.TimeNextBuild(Path.Combine(_root, "log.txt")))
        {
            var result = await new BuildService().RunAsync(new BuildRequest(project), cancellationToken: cancel.Token);
            Assert.True(result.Cancelled);
            Assert.True(capture.Cancelled);
        }
    }

    /// <summary>A real timed build of a small project, twice: the logger works with the installed SDK and a path with spaces.</summary>
    [Fact]
    public async Task ARealTimedBuildIsReadAndItsSecondRunIsUpToDate()
    {
        var project = await ProjectAsync();
        var service = new BuildService();
        BuildInsightReport Read(string log, TimeSpan measured) => BuildInsightLogReader.Read(File.ReadAllText(log),
            new(project, "App.csproj", "Debug", "Build", DateTimeOffset.Now, measured, Cancelled: false));

        var first = Path.Combine(_root, "first log.txt");
        var clock = Stopwatch.StartNew();
        using (BuildService.TimeNextBuild(first)) Assert.Equal(0, (await service.RunAsync(new BuildRequest(project))).ExitCode);
        var report = Read(first, clock.Elapsed);

        Assert.Equal(BuildInsightOutcome.Succeeded, report.Outcome);
        Assert.True(report.HasTimings);
        var built = Assert.Single(report.Projects);
        Assert.Equal((project, BuildInsightProjectState.Built), (built.Path, built.State));
        Assert.True(built.Time > TimeSpan.Zero && built.Time <= report.Total + TimeSpan.FromSeconds(1));
        Assert.Contains(report.Targets, target => target.Name == "CoreCompile");

        var second = Path.Combine(_root, "second log.txt");
        using (BuildService.TimeNextBuild(second)) Assert.Equal(0, (await service.RunAsync(new BuildRequest(project))).ExitCode);
        Assert.Equal(BuildInsightProjectState.UpToDate, Assert.Single(Read(second, clock.Elapsed).Projects).State);
    }
}
