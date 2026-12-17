using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>What Run and Debug build first, and how a failed build of a project alone is recognised. No build runs here.</summary>
public sealed class ProjectBuildsTests
{
    private static readonly BuildRequest Build = new("App.csproj", BuildOperation.Build, "Debug", "net10.0", SolutionPath: "Shop.sln");
    private static readonly BuildRequest Run = Build with { Operation = BuildOperation.Run, LaunchProfile = "App" };

    [Fact]
    public void DebuggingBuildsWhatTheSettingSays()
    {
        Assert.Equal(Build, ProjectBuilds.BeforeDebugging(Build, BuildBeforeRun.StartupProjectAndReferences));
        Assert.Equal(Build with { NoDependencies = true }, ProjectBuilds.BeforeDebugging(Build, BuildBeforeRun.StartupProjectOnly));
        Assert.Null(ProjectBuilds.BeforeDebugging(Build, BuildBeforeRun.Nothing));
    }

    [Fact]
    public void RunningBuildsWhatTheSettingSaysAndTheArgumentsSayItToo()
    {
        Assert.Equal(Run, ProjectBuilds.ForRun(Run, BuildBeforeRun.StartupProjectAndReferences));
        var alone = ProjectBuilds.ForRun(Run, BuildBeforeRun.StartupProjectOnly);
        Assert.True(alone.NoDependencies);
        Assert.Contains("-property:BuildProjectReferences=false", BuildService.CreateArguments(alone));
        Assert.DoesNotContain(BuildService.CreateArguments(Run), argument => argument.Contains("BuildProjectReferences", StringComparison.Ordinal));
        var nothing = ProjectBuilds.ForRun(Run, BuildBeforeRun.Nothing);
        Assert.True(nothing.NoBuild);
        Assert.False(nothing.NoDependencies);
    }

    [Fact]
    public void AMissingReferencedAssemblyIsTheOnlyFailureBlamedOnUnbuiltReferences()
    {
        static WorkspaceDiagnostic Diagnostic(string id, string message) => new(id, message, "Error", "App.cs", 1, 1, 0, 0);
        BuildResult Failed(params WorkspaceDiagnostic[] diagnostics) => new(1, false, diagnostics);

        Assert.True(ProjectBuilds.FailedForUnbuiltReference(Failed(Diagnostic("CS0103", "x"), Diagnostic("CS0006", "Metadata file 'Library.dll' could not be found"))));
        Assert.True(ProjectBuilds.FailedForUnbuiltReference(Failed(Diagnostic("MC1000", "Unknown build error, 'Could not find assembly Library.dll'"))));
        Assert.False(ProjectBuilds.FailedForUnbuiltReference(Failed(Diagnostic("MC1000", "Unknown build error, 'Key cannot be null'"))));
        Assert.False(ProjectBuilds.FailedForUnbuiltReference(Failed(Diagnostic("CS0103", "The name 'x' does not exist"))));
        Assert.False(ProjectBuilds.FailedForUnbuiltReference(new BuildResult(0, false, [Diagnostic("CS0006", "")])));
        Assert.False(ProjectBuilds.FailedForUnbuiltReference(new BuildResult(1, true, [Diagnostic("CS0006", "")])));
    }
}
