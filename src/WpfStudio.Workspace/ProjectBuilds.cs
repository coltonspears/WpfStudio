using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// The builds that work on one project of a solution: what Run and Debug build first, and how to tell that a build of a
/// project alone failed because a project it references was never built.
/// </summary>
public static class ProjectBuilds
{
    /// <summary>
    /// The build Debug runs before it starts <paramref name="build"/>'s project, by <paramref name="choice"/>; null when nothing
    /// is to be built and the last build is started as it is.
    /// </summary>
    public static BuildRequest? BeforeDebugging(BuildRequest build, BuildBeforeRun choice) => choice switch
    {
        BuildBeforeRun.Nothing => null,
        BuildBeforeRun.StartupProjectOnly => build with { NoDependencies = true },
        _ => build
    };

    /// <summary>Run without debugging, which builds as part of starting, by <paramref name="choice"/>.</summary>
    public static BuildRequest ForRun(BuildRequest run, BuildBeforeRun choice) => choice switch
    {
        BuildBeforeRun.Nothing => run with { NoBuild = true },
        BuildBeforeRun.StartupProjectOnly => run with { NoDependencies = true },
        _ => run
    };

    /// <summary>What to say when Run or Debug is to start the last build of a project and there is none.</summary>
    public static string NoBuildToRun(string projectPath, string configuration, string program) =>
        $"{Path.GetFileNameWithoutExtension(projectPath)} has no {configuration} build to run: {program} does not exist. " +
        "Build the project first, or choose what to build before running in Settings > Debugging.";

    /// <summary>
    /// True when a build that left referenced projects alone failed because one of them has no build output yet: the compiler
    /// cannot find its assembly (CS0006), or WPF's markup compiler cannot (MC1000 naming a .dll).
    /// </summary>
    public static bool FailedForUnbuiltReference(BuildResult result) =>
        result is { Cancelled: false, ExitCode: not 0 } && result.Diagnostics.Any(diagnostic => diagnostic.Id == "CS0006"
            || (diagnostic.Id == "MC1000" && diagnostic.Message.Contains(".dll", StringComparison.OrdinalIgnoreCase)));
}
