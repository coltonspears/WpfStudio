using System.Diagnostics;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Build › Build with timing report through the shell, with the build process replaced: the substitute records the
/// arguments it was given and writes, where the timed build asked for its log, lines of a log captured from a real failed
/// dotnet build (see Core's Build/Insights/Data/two-projects-failed.txt). The builds fail on purpose: a successful one
/// refreshes the project model from disk, which this fixture has none of.
/// </summary>
public sealed class BuildInsightsShellTests
{
    private const string FailedLog = """
Build started 12/17/2026 21:10:22.
Logging verbosity is set to: Normal.     1>Project "/home/dev/src/two/Two.slnx" on node 1 (Restore target(s)).
   1:2>Project "/home/dev/src/two/Two.slnx" on node 1 (default targets).
     1>ValidateSolutionConfiguration:
         Building solution configuration "Debug|Any CPU".
   1:2>Project "/home/dev/src/two/Two.slnx" (1:2) is building "/home/dev/src/two/Lib/Lib.csproj" (3:7) on node 2 (default targets).
     3>GenerateTargetFrameworkMonikerAttribute:
       Skipping target "GenerateTargetFrameworkMonikerAttribute" because all output files are up-to-date with respect to the input files.
       CoreGenerateAssemblyInfo:
       Skipping target "CoreGenerateAssemblyInfo" because all output files are up-to-date with respect to the input files.
       _GenerateSourceLinkFile:
         Source Link is empty, file 'obj/Debug/net10.0/Lib.sourcelink.json' does not exist.
       CoreCompile:
     3>Done Building Project "/home/dev/src/two/Lib/Lib.csproj" (default targets).
   1:2>Project "/home/dev/src/two/Two.slnx" (1:2) is building "/home/dev/src/two/App/App.csproj" (2:6) on node 1 (default targets).
     2>GenerateTargetFrameworkMonikerAttribute:
       Skipping target "GenerateTargetFrameworkMonikerAttribute" because all output files are up-to-date with respect to the input files.
       CoreGenerateAssemblyInfo:
       Skipping target "CoreGenerateAssemblyInfo" because all output files are up-to-date with respect to the input files.
       _GenerateSourceLinkFile:
         Source Link is empty, file 'obj/Debug/net10.0/App.sourcelink.json' does not exist.
       CoreCompile:
         Setting DOTNET_ROOT to '/opt/dotnet-root/usr/share/dotnet'
     2>/home/dev/src/two/App/Program.cs(1,36): error CS1002: ; expected [/home/dev/src/two/App/App.csproj]
         CompilerServer: server - server processed compilation - App (net10.0)
     2>Done Building Project "/home/dev/src/two/App/App.csproj" (default targets) -- FAILED.
     1>Done Building Project "/home/dev/src/two/Two.slnx" (default targets) -- FAILED.

Project Evaluation Performance Summary:
       32 ms  /home/dev/src/two/Lib/Lib.csproj   2 calls
       84 ms  /home/dev/src/two/Two.slnx.metaproj   2 calls
      327 ms  /home/dev/src/two/App/App.csproj   2 calls

Project Performance Summary:
      634 ms  /home/dev/src/two/Lib/Lib.csproj  10 calls
                  0 ms  _IsProjectRestoreSupported                 2 calls
                  1 ms  _GenerateRestoreProjectPathWalk            2 calls
                  6 ms  _GenerateRestoreGraphProjectEntry          1 calls
                  8 ms  _GenerateProjectRestoreGraph               1 calls
                  1 ms  GetTargetFrameworks                        1 calls
                  0 ms  GetNativeManifest                          1 calls
     1011 ms  /home/dev/src/two/App/App.csproj   6 calls
                  7 ms  _IsProjectRestoreSupported                 2 calls
                 17 ms  _GenerateRestoreProjectPathWalk            1 calls
                 75 ms  _GenerateRestoreGraphProjectEntry          1 calls
                 20 ms  _GenerateProjectRestoreGraph               1 calls
     1810 ms  /home/dev/src/two/Two.slnx   2 calls
                786 ms  Restore                                    1 calls

Target Performance Summary:
       21 ms  ResolveAssemblyReferences                  2 calls
      823 ms  CoreCompile                                2 calls

Task Performance Summary:
        6 ms  Copy                                       2 calls
      820 ms  Csc                                        2 calls
     1929 ms  MSBuild                                   12 calls

Build FAILED.

       "/home/dev/src/two/Two.slnx" (default target) (1:2) ->
       "/home/dev/src/two/App/App.csproj" (default target) (2:6) ->
       (CoreCompile target) -> 
         /home/dev/src/two/App/Program.cs(1,36): error CS1002: ; expected [/home/dev/src/two/App/App.csproj]

    0 Warning(s)
    1 Error(s)

FileLogger wrote to: /home/dev/src/two-failed.log

Time Elapsed 00:00:02.03
""";

    private sealed class FakeBuilds
    {
        public List<string[]> Arguments { get; } = [];
        public List<IDictionary<string, string?>> Environments { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Waits for cancellation after writing what a build writes before it is stopped.</summary>
        public bool WaitForCancel { get; set; }

        public async Task<int> RunAsync(ProcessStartInfo start, Action<string, bool> line, CancellationToken cancellationToken)
        {
            Arguments.Add([.. start.ArgumentList]);
            Environments.Add(new Dictionary<string, string?>(start.Environment));
            var logArgument = start.ArgumentList.FirstOrDefault(argument => argument.StartsWith("-flp9:", StringComparison.Ordinal));
            var log = logArgument?[(logArgument.IndexOf("LogFile=", StringComparison.Ordinal) + "LogFile=".Length)..];
            line("/home/dev/src/two/App/Program.cs(1,36): error CS1002: ; expected [/home/dev/src/two/App/App.csproj]", false);
            if (WaitForCancel)
            {
                // Everything before the closing summary: a stopped build never writes it.
                if (log is not null) await File.WriteAllTextAsync(log, FailedLog[..FailedLog.IndexOf("Project Evaluation Performance Summary:", StringComparison.Ordinal)], CancellationToken.None);
                Started.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            if (log is not null) await File.WriteAllTextAsync(log, FailedLog, CancellationToken.None);
            Started.TrySetResult();
            return 1;
        }
    }

    private static async Task<string> OpenAsync(ShellTestContext test)
    {
        var project = await test.CreateFileAsync("Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        test.Shell.Workspace = new(project, "Test", [], []);
        return project;
    }

    [Fact]
    public async Task ATimedBuildRunsTheNormalBuildWithTheLoggerAddedAndShowsTheReport()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        var project = await OpenAsync(test);
        var builds = new FakeBuilds();

        using (BuildService.SubstituteProcesses(builds.RunAsync)) await shell.BuildWithTimingReportCommand.ExecuteAsync(null);

        var arguments = Assert.Single(builds.Arguments);
        var normal = BuildService.CreateArguments(new BuildRequest(Path.GetFullPath(project)));
        Assert.Equal(normal, arguments[..^1]);
        Assert.StartsWith("-flp9:PerformanceSummary;Verbosity=normal;", arguments[^1], StringComparison.Ordinal);
        Assert.Equal("en", builds.Environments[0]["DOTNET_CLI_UI_LANGUAGE"]);
        // Problems and Output are fed as for a normal build.
        Assert.Contains(shell.BuildAndLaunch.BuildDiagnostics, diagnostic => diagnostic.Id == "CS1002");
        Assert.Contains("error CS1002", shell.Output, StringComparison.Ordinal);

        var insights = shell.BuildInsights;
        Assert.True(insights.IsOpen);
        Assert.True(shell.Designer.IsOverlayOpen);
        Assert.Equal(BuildInsightOutcome.Failed, insights.Report!.Outcome);
        Assert.Equal(("Shop.csproj", "Debug", "Build"), (insights.Report.Scope, insights.Report.Configuration, insights.Report.Operation));
        Assert.StartsWith("Build of Shop.csproj (Debug) failed after ", insights.Headline, StringComparison.Ordinal);
        Assert.Equal(["App", "Lib"], insights.Projects.Select(row => row.Name));
        Assert.Equal(BuildInsightProjectState.Failed, insights.Projects[0].Project.State);
        Assert.Contains(insights.Targets, row => row.Name == "CoreCompile" && row.Description == "The compiler");
        Assert.NotEmpty(insights.Findings);
        Assert.False(insights.HasComparison);
        // The log was read and deleted.
        Assert.False(File.Exists(arguments[^1][(arguments[^1].IndexOf("LogFile=", StringComparison.Ordinal) + "LogFile=".Length)..]));

        insights.Search = "lib";
        Assert.Equal(["Lib"], insights.Projects.Select(row => row.Name));
        insights.ClearSearchCommand.Execute(null);
        Assert.Equal(2, insights.Projects.Count);

        insights.CopyAsTextCommand.Execute(null);
        Assert.StartsWith("Build of Shop.csproj (Debug) failed after ", Assert.Single(test.Desktop.Copied), StringComparison.Ordinal);
        var csv = Path.Combine(test.Root, "times.csv");
        test.Dialogs.SavePaths.Enqueue(csv);
        await insights.SaveCsvCommand.ExecuteAsync(null);
        Assert.StartsWith("Kind,Name,Milliseconds,Calls,Share,State,Warnings,Errors", await File.ReadAllTextAsync(csv), StringComparison.Ordinal);

        insights.CloseCommand.Execute(null);
        Assert.False(insights.IsOpen);
        Assert.False(shell.Designer.IsOverlayOpen);
    }

    [Fact]
    public async Task ANormalBuildPassesNoExtraArgumentsBeforeOrAfterATimedOne()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        var project = await OpenAsync(test);
        var builds = new FakeBuilds();
        var expected = BuildService.CreateArguments(new BuildRequest(Path.GetFullPath(project)));

        using (BuildService.SubstituteProcesses(builds.RunAsync))
        {
            await shell.BuildCommand.ExecuteAsync(null);
            await shell.BuildWithTimingReportCommand.ExecuteAsync(null);
            shell.BuildInsights.CloseCommand.Execute(null);
            await shell.BuildCommand.ExecuteAsync(null);
            await shell.RebuildCommand.ExecuteAsync(null);
        }

        Assert.Equal(4, builds.Arguments.Count);
        Assert.Equal(expected, builds.Arguments[0]);
        Assert.Equal(expected, builds.Arguments[2]);
        Assert.Equal(BuildService.CreateArguments(new BuildRequest(Path.GetFullPath(project), BuildOperation.Rebuild)), builds.Arguments[3]);
        foreach (var index in new[] { 0, 2, 3 })
        {
            Assert.DoesNotContain(builds.Arguments[index], argument => argument.StartsWith("-flp", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(Environment.GetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE"), builds.Environments[index].TryGetValue("DOTNET_CLI_UI_LANGUAGE", out var language) ? language : null);
        }
        // The normal builds open no report.
        Assert.False(shell.BuildInsights.IsOpen);
    }

    [Fact]
    public async Task ACancelledTimedBuildShowsWhatItSawAndSaysItDidNotFinish()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        await OpenAsync(test);
        var builds = new FakeBuilds { WaitForCancel = true };

        using (BuildService.SubstituteProcesses(builds.RunAsync))
        {
            var build = shell.RebuildWithTimingReportCommand.ExecuteAsync(null);
            await builds.Started.Task.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.True(shell.IsBusy);
            Assert.False(shell.BuildCommand.CanExecute(null));
            shell.CancelOperationCommand.Execute(null);
            await build.WaitAsync(TimeSpan.FromMinutes(1));
        }

        var insights = shell.BuildInsights;
        Assert.True(insights.IsOpen);
        Assert.Equal(BuildInsightOutcome.Cancelled, insights.Report!.Outcome);
        Assert.True(insights.DidNotFinish);
        Assert.False(insights.HasTimings);
        Assert.Contains("was cancelled after", insights.Headline, StringComparison.Ordinal);
        Assert.Equal("NoTimings", Assert.Single(insights.Findings).Rule);
        // What it saw before it was stopped.
        Assert.Equal(["Lib", "App"], insights.Projects.Select(row => row.Name));
        Assert.Equal(BuildInsightProjectState.Failed, insights.Projects.Single(row => row.Name == "App").Project.State);
    }

    [Fact]
    public async Task TheHistoryListsTheEarlierRunAndTheReportComparesWithIt()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        await OpenAsync(test);
        var builds = new FakeBuilds();

        using (BuildService.SubstituteProcesses(builds.RunAsync))
        {
            await shell.BuildWithTimingReportCommand.ExecuteAsync(null);
            var first = shell.BuildInsights.Report!;
            shell.BuildInsights.CloseCommand.Execute(null);
            await shell.BuildWithTimingReportCommand.ExecuteAsync(null);

            var insights = shell.BuildInsights;
            Assert.Equal(2, insights.History.Count);
            Assert.Same(insights.Report, insights.History[0].Report);
            Assert.Equal(first.StartedAt, insights.History[1].Report.StartedAt);
            Assert.True(insights.HasComparison);
            Assert.StartsWith("Compared with the timed build of ", insights.ComparisonText, StringComparison.Ordinal);

            insights.SelectedRun = insights.History[1];
            Assert.Equal(first.StartedAt, insights.Report!.StartedAt);
            Assert.False(insights.HasComparison);

            // It is kept with the workspace: reopening the report later finds both runs.
            insights.CloseCommand.Execute(null);
            await shell.ShowTimingReportCommand.ExecuteAsync(null);
            Assert.True(insights.IsOpen);
            Assert.Equal(2, insights.History.Count);
        }
    }
}
