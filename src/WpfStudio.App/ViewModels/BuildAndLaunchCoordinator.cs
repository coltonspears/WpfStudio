using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Features.Output;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;
using WpfStudio.Hosting;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Runtime.Inspection;
using WpfStudio.Workspace;
using WpfStudio.Extensibility.Ide.Building;
using CommunityToolkit.Mvvm.Messaging;

namespace WpfStudio.App.ViewModels;

internal interface IBuildAndLaunchHost
{
    WorkspaceSnapshot? Workspace { get; }
    WorkspaceProject? StartupProject { get; }
    string Configuration { get; }
    /// <summary>The projects of the solution the user chose to load, or null when the workspace file decides; a build of the solution builds these.</summary>
    IReadOnlyList<string>? ChosenProjects { get; }
    /// <summary>What Run and Debug build before they start the startup project.</summary>
    BuildBeforeRun BuildBeforeRun { get; }
    string? TargetFramework { get; set; }
    string? LaunchProfile { get; set; }
    string Status { get; set; }
    ObservableCollection<WorkspaceProject> Projects { get; }
    ObservableCollection<string> TargetFrameworks { get; }
    ObservableCollection<string> LaunchProfiles { get; }
    BuildService Build { get; }
    IUiDispatcher Dispatcher { get; }
    IUserDialogService Dialogs { get; }
    SolutionExplorerViewModel Explorer { get; }
    DebuggerViewModel Debugger { get; }
    InspectionViewModel LiveInspection { get; }
    InspectionSourceVerifier InspectionSources { get; }
    IAsyncRelayCommand RunCommand { get; }
    /// <summary>Cancelled when the shell closes.</summary>
    CancellationToken Lifetime { get; }
    Task GuardAsync(Func<Task> action);
    void RequestTool(string name);
    /// <param name="source">One of <see cref="OutputSources"/>.</param>
    void AppendOutput(string line, string source);
    /// <summary>Empties the Output pane for an operation that writes to these sources.</summary>
    void BeginOutput(params string[] sources);
    /// <summary>A project's app is about to start (Run, Debug, Hot Reload, live inspection): App logs… filters This run from here.</summary>
    void AppRunStarting(string projectPath);
    void RefreshEditorDiagnostics();
    Task RefreshProjectModelAfterBuildAsync();
    /// <summary>A build or rebuild succeeded and has let go of the workspace.</summary>
    void BuildSucceeded();
    /// <summary>A build begins, alone or before a test run. It is over when the workspace is let go of.</summary>
    void BuildStarted();
    /// <summary>The build failed, and was not stopped by the user.</summary>
    void BuildFailed();

    /// <summary>
    /// Carries the start and the end of each build to extensions.
    /// </summary>
    IMessenger Messenger { get; }
    void ReportBackgroundFault(Exception fault);
}

/// <summary>
/// Orchestrates build/run/test/debug/inspection launches, launch-choice discovery, and build diagnostic aggregation.
/// </summary>
internal sealed partial class BuildAndLaunchCoordinator(
    IBuildAndLaunchHost host,
    WorkspaceLifecycleCoordinator lifecycle,
    DocumentSessionManager documents)
{
    private readonly List<WorkspaceDiagnostic> _buildDiagnostics = [];
    private int _launchChoicesGeneration;
    // The discovery evaluates the startup project with `dotnet msbuild`, a process whose working directory is the project's
    // folder. It is ended when a newer refresh, a closed solution or the closed shell makes its answer useless, and the
    // shell waits for it, so that the folder is free once the shell has closed.
    private CancellationTokenSource? _launchChoicesStop;
    private Task _launchChoicesDiscovery = Task.CompletedTask;

    public IReadOnlyList<WorkspaceDiagnostic> BuildDiagnostics => _buildDiagnostics;

    public void ClearBuildDiagnostics() => _buildDiagnostics.Clear();

    /// <summary>Lists the startup project's frameworks and launch profiles, first ending a listing still running for an earlier choice.</summary>
    public async Task RefreshLaunchChoicesAsync()
    {
        CancelLaunchChoices();
        if (host.StartupProject == null) return;
        var path = host.StartupProject.ProjectPath;
        var configuration = host.Configuration;
        var generation = ++_launchChoicesGeneration;
        IReadOnlyList<LaunchTarget> targets;
        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime))
        {
            _launchChoicesStop = stop;
            try
            {
                var discovery = host.Build.DiscoverLaunchTargetsAsync(path, stop.Token, configuration);
                // The listing cancelled above may still be ending its process, and the shell waits for that one too.
                var previous = _launchChoicesDiscovery;
                _launchChoicesDiscovery = previous.IsCompleted ? discovery : Task.WhenAll(previous, discovery);
                targets = await discovery;
            }
            // A newer refresh or the closing shell ended it; neither is a failure worth reporting.
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            finally
            {
                Interlocked.CompareExchange(ref _launchChoicesStop, null, stop);
            }
        }
        if (generation != _launchChoicesGeneration || host.StartupProject?.ProjectPath != path || host.Configuration != configuration) return;
        var previousFramework = host.TargetFramework; var previousProfile = host.LaunchProfile;
        using (lifecycle.BeginUpdatingChoices())
        {
            host.TargetFrameworks.Clear(); host.LaunchProfiles.Clear();
            var target = targets.FirstOrDefault();
            if (target != null)
            {
                foreach (var framework in target.TargetFrameworks) host.TargetFrameworks.Add(framework);
                foreach (var profile in target.Profiles) host.LaunchProfiles.Add(profile.Name);
            }
            host.TargetFramework = previousFramework != null && host.TargetFrameworks.Contains(previousFramework) ? previousFramework : host.TargetFrameworks.FirstOrDefault() ?? host.StartupProject.TargetFramework;
            host.LaunchProfile = previousProfile != null && host.LaunchProfiles.Contains(previousProfile) ? previousProfile : host.LaunchProfiles.FirstOrDefault();
        }
    }

    /// <summary>
    /// Ends the launch-choice listing still running and waits until its MSBuild process has exited, so the startup project's
    /// folder is no longer the working directory of a process the shell started.
    /// </summary>
    public async Task StopLaunchChoicesAsync()
    {
        CancelLaunchChoices();
        try
        {
            await _launchChoicesDiscovery.ConfigureAwait(false);
        }
        // The refresh that started it reports its own failures; only the end of its process matters here.
        catch (Exception)
        {
        }
    }

    private void CancelLaunchChoices()
    {
        try
        {
            Volatile.Read(ref _launchChoicesStop)?.Cancel();
        }
        // Its refresh finished in the meantime, and nothing is left to end.
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Builds the solution or project chosen in Solution Explorer instead of the whole workspace.</summary>
    public Task RunSelectedBuildAsync(BuildOperation operation, CancellationToken cancel)
    {
        if (host.Explorer.SelectedNode is { CanBuild: true } node) return RunBuildAsync(operation, cancel, node.Path);
        host.Status = "Select a solution or project in Solution Explorer";
        return Task.CompletedTask;
    }

    /// <summary>
    /// The opened solution, for a project built from it. For a solution filter it is the solution the filter points at, whose
    /// folder Visual Studio's MSBuild receives as SolutionDir.
    /// </summary>
    public string? SolutionPathFor(string path) => host.Workspace is { } workspace && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        && !workspace.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? workspace.SolutionPath ?? workspace.Path : null;

    /// <summary>
    /// A build of <paramref name="path"/> as the workspace has it loaded: the solution with only the projects the user chose to load,
    /// and anything else as it is. A solution filter (.slnf) needs nothing here: MSBuild builds what it lists.
    /// </summary>
    public BuildRequest RequestFor(string path, BuildOperation operation, string? framework = null, string? profile = null, bool noDependencies = false) =>
        new(path, operation, host.Configuration, framework, profile, SolutionPath: SolutionPathFor(path), NoDependencies: noDependencies,
            Projects: host.Workspace is { } workspace && path.Equals(workspace.Path, StringComparison.OrdinalIgnoreCase) ? host.ChosenProjects : null);

    /// <param name="target">The project or solution to build; null builds the workspace, or for Run starts the startup project.</param>
    /// <param name="noDependencies">Leaves the projects <paramref name="target"/> references alone: they are neither built nor cleaned.</param>
    public Task RunBuildAsync(BuildOperation operation, CancellationToken cancel, string? target = null, bool noDependencies = false) => host.GuardAsync(async () =>
    {
        if (host.Workspace == null || lifecycle.TryEnter(cancel) is not { } lease) return;
        var source = operation == BuildOperation.Run ? OutputSources.Run : OutputSources.Build;
        host.RequestTool(Workbenches.Output);
        host.BeginOutput(source);
        var refreshModel = false;
        try
        {
            if (!await documents.SaveAllDocumentsAsync()) return;
            var path = target ?? (operation == BuildOperation.Run ? host.StartupProject?.ProjectPath ?? host.Workspace.Path : host.Workspace.Path);
            var name = Path.GetFileNameWithoutExtension(path);
            var label = noDependencies ? $"{operation} only {name}" : target == null ? operation.ToString() : $"{operation} {name}";
            // The selected framework belongs to the startup project; another project builds each of its frameworks.
            var framework = Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                && (target == null || path.Equals(host.StartupProject?.ProjectPath, StringComparison.OrdinalIgnoreCase)) ? host.TargetFramework : null;
            var request = RequestFor(path, operation, framework, host.LaunchProfile, noDependencies);
            if (operation == BuildOperation.Run) request = ProjectBuilds.ForRun(request, host.BuildBeforeRun);
            // Say what is left out, so that a build of part of the solution is never taken for a build of all of it.
            var scope = path.Equals(host.Workspace.Path, StringComparison.OrdinalIgnoreCase) && LoadedProjects.Unloaded(host.Workspace) is { Count: > 0 } left
                ? $" · {LoadedProjects.InSolution(host.Workspace).Count} of {host.Workspace.SolutionProjects!.Count} projects: the {left.Count} not loaded are left alone, and so is every project in another language that no loaded project references"
                : request.NoBuild ? " · the last build, without building"
                : request.NoDependencies ? " · the projects it references are left alone" : "";
            host.Status = label + scope + "…";
            if (scope.Length > 0) host.AppendOutput(label + scope, source);
            using var progress = CreateBuildProgress(source);
            BuildResult result;
            if (operation == BuildOperation.Run) host.AppRunStarting(path);
            else host.BuildStarted();
            var action = ActionOf(operation);
            if (action is { } started)
            {
                host.Messenger.Send(new BuildStartedMessage(started, target));
            }

            var kind = BuildResultKind.Failed;
            try
            {
                result = await host.Build.RunAsync(request, progress, lease.Token);
                kind = result.Cancelled ? BuildResultKind.Cancelled : result.ExitCode == 0 ? BuildResultKind.Succeeded : BuildResultKind.Failed;
            }
            catch (FileNotFoundException exception) when (request.NoBuild)
            {
                // "Nothing (run the last build)" with no build yet.
                progress.Flush(); host.AppendOutput(exception.Message, source); host.Status = exception.Message;
                return;
            }
            finally
            {
                // Also after a fault: whoever heard the start waits for the end.
                if (action is { } ended)
                {
                    host.Messenger.Send(new BuildEndedMessage(ended, target, kind));
                }
            }
            progress.Flush();
            host.Status = result.Cancelled ? "Cancelled" : result.ExitCode == 0 ? label + " succeeded" + scope : label + $" failed (exit {result.ExitCode})";
            if (request.NoDependencies && ProjectBuilds.FailedForUnbuiltReference(result))
            {
                var hint = $"{label} failed because a project {name} references has not been built yet. Build its references once first: Build {name} builds it with them.";
                host.AppendOutput(hint, source); host.Status = hint;
            }
            if (!result.Cancelled && result.ExitCode != 0 && operation != BuildOperation.Run) host.BuildFailed();
            refreshModel = result.ExitCode == 0 && operation is BuildOperation.Build or BuildOperation.Rebuild or BuildOperation.Restore;
        }
        finally { lifecycle.EndOperation(lease); }
        // Restore and build write the assets and generated sources the project model reads. The model refreshes in place, as for
        // an edited project file: the language service keeps answering, the gate is free at once, and the build's result stays shown.
        // Reloading inside the gate restarted the worker and kept the whole shell busy for a full MSBuild load after every build.
        if (refreshModel) host.RefreshProjectModelAfterBuildAsync().Forget(host.ReportBackgroundFault);
        if (refreshModel && operation is BuildOperation.Build or BuildOperation.Rebuild) host.BuildSucceeded();
    });

    /// <summary>Saves, builds what <paramref name="targets"/> names and then runs its tests, all under one lease, so Stop ends whichever part is going on.</summary>
    /// <param name="configurationOverride">The configuration to build and test in place of the build toolbar's, as a test run setup chooses.</param>
    public Task RunTestsAsync(Func<CancellationToken, Task<IReadOnlyList<string>>> targets, Func<string, CancellationToken, Task<string>> run, CancellationToken cancel,
        string? configurationOverride = null) => host.GuardAsync(async () =>
    {
        if (host.Workspace == null || lifecycle.TryEnter(cancel) is not { } lease) return;
        try
        {
            if (!await documents.SaveAllDocumentsAsync()) return;
            // They may be debugged.
            using var starting = host.Debugger.BeginProgram();
            var paths = await targets(lease.Token);
            if (paths.Count == 0) return;
            var configuration = configurationOverride ?? host.Configuration;
            host.BeginOutput(OutputSources.Build, OutputSources.Tests);
            host.BuildStarted();
            using (var progress = CreateBuildProgress())
                foreach (var path in paths)
                {
                    host.Status = $"Building {Path.GetFileNameWithoutExtension(path)} to test it…";
                    var result = await host.Build.RunAsync(RequestFor(path, BuildOperation.Build) with { Configuration = configuration }, progress, lease.Token);
                    progress.Flush();
                    if (result.Cancelled) { host.Status = "Cancelled"; return; }
                    if (result.ExitCode == 0) continue;
                    host.Status = "No test was run: the build failed";
                    host.BuildFailed();
                    host.RequestTool(Workbenches.Output);
                    return;
                }
            host.Status = await run(configuration, lease.Token);
        }
        catch (OperationCanceledException) when (lease.Token.IsCancellationRequested) { host.Status = "Cancelled"; }
        finally { lifecycle.EndOperation(lease); }
    });

    public Task DebugAsync(CancellationToken cancel) => host.GuardAsync(async () =>
    {
        if (host.Debugger.IsStopped) { await host.Debugger.ContinueCommand.ExecuteAsync(null); return; }
        if (host.Debugger.IsActive) { host.Status = "The debugger is already running"; return; }
        if (lifecycle.IsBusy || host.StartupProject == null) return;
        if (ProjectDiscovery.TargetsNetFramework(host.StartupProject, host.TargetFramework))
        {
            // netcoredbg debugs .NET (Core) processes only; the .NET Framework runtime needs Visual Studio's debugger.
            if (await host.Dialogs.ConfirmAsync("Run without debugging", $"{host.StartupProject.Name} targets .NET Framework. The bundled debugger supports .NET 5 and later only. Run it without debugging instead?"))
                await WorkspaceLifecycleCoordinator.ExecuteWhenAvailableAsync(host.RunCommand);
            else host.Status = "Debugging .NET Framework applications isn't supported. Use Run without debugging (Ctrl+F5).";
            return;
        }
        if (!await EnsureDebuggerAsync()) return;
        if (host.StartupProject == null) return;
        // The install prompt keeps the dispatcher running, so a build may have started behind it.
        if (lifecycle.TryEnter(cancel) is not { } lease) { host.Status = "Wait for the current workspace operation to finish"; return; }
        host.RequestTool(Workbenches.Debugger);
        try
        {
            if (!await documents.SaveAllDocumentsAsync()) return;
            using var starting = host.Debugger.BeginProgram();
            if (host.StartupProject is not { } project) return;
            var configuration = host.Configuration;
            var framework = host.TargetFramework;
            var profile = host.LaunchProfile;
            if (ProjectBuilds.BeforeDebugging(RequestFor(project.ProjectPath, BuildOperation.Build, framework), host.BuildBeforeRun) is { } build)
            {
                host.Status = build.NoDependencies ? $"Building {project.Name} for debug, without the projects it references…" : "Building for debug…";
                using var progress = CreateBuildProgress();
                var result = await host.Build.RunAsync(build with { Configuration = configuration }, progress, lease.Token);
                progress.Flush();
                if (result.ExitCode != 0 || result.Cancelled)
                {
                    host.Status = build.NoDependencies && ProjectBuilds.FailedForUnbuiltReference(result)
                        ? $"Debug launch cancelled: a project {project.Name} references has not been built yet. Build {project.Name} once, or build its references before running in Settings > Debugging."
                        : "Debug launch cancelled: build did not succeed";
                    return;
                }
            }
            ResolvedLaunch launch;
            try { launch = await host.Build.ResolveLaunchAsync(project.ProjectPath, configuration, framework, profile, lease.Token); }
            catch (FileNotFoundException exception) when (host.BuildBeforeRun == BuildBeforeRun.Nothing && exception.FileName is { Length: > 0 } program)
            {
                host.Status = ProjectBuilds.NoBuildToRun(project.ProjectPath, configuration, program);
                return;
            }
            host.AppRunStarting(project.ProjectPath);
            await host.Debugger.LaunchAsync(new DebugLaunchConfiguration(launch.Program, launch.WorkingDirectory, launch.Arguments, launch.Environment), lease.Token);
            host.Status = "Debugging " + project.Name + host.BuildBeforeRun switch
            {
                BuildBeforeRun.StartupProjectOnly => ", built without the projects it references, which run as they were last built",
                BuildBeforeRun.Nothing => " as it was last built: nothing was built before it started",
                _ => "",
            };
        }
        finally { lifecycle.EndOperation(lease); }
    });

    /// <summary>Offers to install the debug adapter when it is missing; false when debugging cannot start.</summary>
    public async Task<bool> EnsureDebuggerAsync()
    {
        if (!host.Debugger.IsAdapterMissing) return true;
        host.RequestTool(Workbenches.Debugger);
        host.Status = "Installing the debugger…";
        var ready = await host.Debugger.EnsureAdapterAsync(() => host.Dialogs.ConfirmAsync("Install the debugger",
            $"Debugging needs {host.Debugger.AdapterDescription}, which isn't installed. Download it now (about 5 MB from GitHub), verify its checksum and install it in your WpfStudio profile?"));
        host.Status = ready ? "Debugger installed" : "Debugging needs the debugger. Choose Install debugger in the Debugger pane.";
        return ready;
    }

    public Task LaunchWithInspectionAsync(bool debug, CancellationToken cancel) => host.GuardAsync(async () =>
    {
        if (lifecycle.IsBusy) return;
        if (host.StartupProject is not { } project) { host.Status = "Select a startup project before launching with inspection."; return; }
        if (debug && host.Debugger.IsActive) { host.Status = "Stop the current debugger before launching another application."; return; }
        if (debug && !await EnsureDebuggerAsync()) return;
        var framework = host.TargetFramework ?? project.TargetFramework;
        if (framework == null || !new[] { "net8.0", "net9.0", "net10.0" }.Any(prefix => framework == prefix || framework.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase)))
        { host.Status = "Running-app inspection currently requires an untrimmed .NET 8, 9 or 10 WPF project."; return; }
        string hook = InspectionLaunch.FindStartupHook();
        // The install prompt above keeps the dispatcher running, so a build may have started behind it.
        if (lifecycle.TryEnter(cancel) is not { } operation) { host.Status = "Wait for the current workspace operation to finish"; return; }
        InspectionSession? session = null, attached = null;
        try
        {
            if (!await documents.SaveAllDocumentsAsync()) return;
            using var starting = debug ? host.Debugger.BeginProgram() : null;
            var configuration = host.Configuration; var profile = host.LaunchProfile;
            var sourceWorkspace = host.Workspace;
            host.RequestTool(Workbenches.Output); host.Status = "Building with XAML source information for inspection…";
            using var progress = CreateBuildProgress();
            BuildResult result;
            IReadOnlyList<XamlBuildSource> buildSources;
            // WPF reads its checksum after parsing XAML. Hold ordinary source
            // files read-only for the rebuild so those two reads see identical
            // bytes; a post-build hash alone would not prove that relationship.
            using (var lease = await XamlBuildSourceLease.AcquireAsync((host.LiveInspection.VerifySourceOnBuild ? host.Projects.SelectMany(p => p.Files)
                .Where(f => !f.IsGenerated && f.Kind is "Page" or "ApplicationDefinition")
                .Select(f => f.Path) : []), operation.Token))
            {
                foreach (var issue in lease.Issues) host.AppendOutput("XAML source navigation: " + issue, OutputSources.General);
                result = await host.Build.RunAsync(new(project.ProjectPath, BuildOperation.Rebuild, configuration,
                    framework, XamlDebuggingInformation: true, SolutionPath: SolutionPathFor(project.ProjectPath)), progress, operation.Token);
                buildSources = lease.Sources;
            }
            progress.Flush();
            if (result.Cancelled || result.ExitCode != 0)
            {
                host.Status = "Inspection launch cancelled: build did not succeed." + (host.LiveInspection.VerifySourceOnBuild
                    ? " If a custom build target rewrites XAML, turn off ‘Verify source on build’ in Live XAML and retry." : "");
                return;
            }
            var launch = await host.Build.ResolveLaunchAsync(project.ProjectPath, configuration, framework, profile, operation.Token);
            await host.LiveInspection.DisconnectCommand.ExecuteAsync(null);
            host.InspectionSources.Capture(buildSources, sourceWorkspace);
            session = new InspectionSession();
            var environment = InspectionLaunch.CreateEnvironment(launch.Environment, session, hook);
            host.RequestTool(Workbenches.LiveInspection);
            host.AppRunStarting(project.ProjectPath);
            var connection = host.LiveInspection.AttachAsync(attached = session, debug, operation.Token);
            // AttachAsync owns disposal from here: it disposes a session it does not adopt, and
            // Disconnect one it did. The launch environment applies to the target only, never the build or adapter.
            session = null;
            if (debug)
            {
                await host.Debugger.LaunchAsync(new DebugLaunchConfiguration(launch.Program, launch.WorkingDirectory,
                    launch.Arguments, environment), operation.Token);
                host.LiveInspection.SetDebuggerState(host.Debugger.IsStopped);
            }
            else
            {
                var start = InspectionLaunch.CreateStartInfo(launch, environment);
                // The debugger owns output capture for debug launches. A standalone
                // application must not block on redirected streams nobody drains.
                start.RedirectStandardOutput = false; start.RedirectStandardError = false;
                using var target = StartTarget(start);
                attached.ExpectProcess(target.Id);
            }
            await connection;
            host.Status = host.LiveInspection.IsConnected ? "Inspecting " + project.Name : host.LiveInspection.Status;
        }
        catch
        {
            if (attached != null) await host.LiveInspection.DisconnectCommand.ExecuteAsync(null);
            throw;
        }
        finally
        {
            if (session != null) await session.DisposeAsync();
            lifecycle.EndOperation(operation);
        }
    });

    private static BuildAction? ActionOf(BuildOperation operation) => operation switch
    {
        BuildOperation.Build   => BuildAction.Build,
        BuildOperation.Rebuild => BuildAction.Rebuild,
        BuildOperation.Clean   => BuildAction.Clean,
        _                      => null
    };

    private static Process StartTarget(ProcessStartInfo start)
    {
        try { return Process.Start(start) ?? throw new InvalidOperationException("The target application could not be launched."); }
        catch (Win32Exception exception) when (PrivilegeLevel.WhyNotStarted(exception, start.FileName) is { } reason) { throw new InvalidOperationException(reason, exception); }
    }

    public BufferedBuildProgress CreateBuildProgress(string source = OutputSources.Build)
    {
        _buildDiagnostics.Clear(); host.RefreshEditorDiagnostics();
        return new(host.Dispatcher, batch =>
        {
            host.AppendOutput(string.Join(Environment.NewLine, batch.Select(e => e.Text)), source);
            foreach (var entry in batch.Where(e => e.Diagnostic != null))
            {
                if (_buildDiagnostics.Count >= 2000) _buildDiagnostics.RemoveAt(0);
                _buildDiagnostics.Add(entry.Diagnostic!);
            }
            host.RefreshEditorDiagnostics();
        });
    }
}
