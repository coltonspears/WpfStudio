using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.LaunchSets;

/// <summary>
/// The run plumbing a launch set starts its projects through: the same build service and debugger that Run and Start debugging
/// use for the single startup project. Tests put a recording fake in its place so that no program has to start.
/// </summary>
internal interface ILaunchSetPlumbing
{
    /// <summary>
    /// Builds, or for <see cref="BuildOperation.Run"/> with <see cref="BuildRequest.NoBuild"/> starts the program the last build
    /// produced and completes when it exits. Cancelling ends the process.
    /// </summary>
    Task<BuildResult> RunAsync(BuildRequest request, IProgress<BuildOutputEvent> progress, CancellationToken cancellationToken);
    Task<ResolvedLaunch> ResolveLaunchAsync(string projectPath, string configuration, string? targetFramework, string? launchProfile, CancellationToken cancellationToken);
    /// <summary>Starts the program under the debugger; completes once it is launched.</summary>
    Task DebugAsync(DebugLaunchConfiguration configuration, CancellationToken cancellationToken);
}

internal sealed class LaunchSetPlumbing(BuildService build, DebuggerViewModel debugger) : ILaunchSetPlumbing
{
    public Task<BuildResult> RunAsync(BuildRequest request, IProgress<BuildOutputEvent> progress, CancellationToken cancellationToken) => build.RunAsync(request, progress, cancellationToken);

    public Task<ResolvedLaunch> ResolveLaunchAsync(string projectPath, string configuration, string? targetFramework, string? launchProfile, CancellationToken cancellationToken) =>
        build.ResolveLaunchAsync(projectPath, configuration, targetFramework, launchProfile, cancellationToken);

    public Task DebugAsync(DebugLaunchConfiguration configuration, CancellationToken cancellationToken) => debugger.LaunchAsync(configuration, cancellationToken);
}
