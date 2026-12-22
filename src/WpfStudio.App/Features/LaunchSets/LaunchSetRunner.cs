using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Run.LaunchSets;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.LaunchSets;

/// <summary>
/// Starts the projects of a launch set: saves, builds what they need once, then starts each that is not set to None, in the
/// set's order, as its own process through the run plumbing, with its Output lines prefixed by its name. Start debugging puts the
/// debugger on the entry set to Start and runs the rest without it.
/// <para>
/// The run holds the workspace gate while any program it started without the debugger is running, as Run without debugging
/// does for one, so the toolbar's Stop ends them all. Stop debugging (Shift+F5) ends them all too. When one program exits the
/// others go on, and the status bar says which are still running.
/// </para>
/// </summary>
internal sealed class LaunchSetRunner(IBuildAndLaunchHost host, WorkspaceLifecycleCoordinator lifecycle, DocumentSessionManager documents,
    BuildAndLaunchCoordinator builds, Func<ILaunchSetPlumbing> plumbing)
{
    private Task _run = Task.CompletedTask;
    private CancellationTokenSource? _stop;

    /// <summary>True while programs of a set are running.</summary>
    public bool IsRunning => !_run.IsCompleted;

    /// <summary>
    /// Run without debugging returns when every program of the set has exited, as Run does for one project, so its own Cancel
    /// ends them. Start debugging returns once everything has started, as Start debugging does for one project: F5 has to be
    /// free again to continue the program at a breakpoint while the others keep running. From then on <paramref name="cancel"/>
    /// no longer reaches the set, since the next F5 cancels the previous execution's token; Stop, Cancel running operation and
    /// Stop debugging end it.
    /// </summary>
    public async Task RunAsync(LaunchSet set, bool debug, CancellationToken cancel)
    {
        // Restart debugging stops the set and starts it again straight away: the stopped run lets go of the gate first.
        if (!_run.IsCompleted && _stop?.IsCancellationRequested == true) await _run;
        // A set is still running (F5 is free again once a debugged set has started): it stays the one Stop ends.
        if (!_run.IsCompleted)
        {
            host.Status = "Wait for the current workspace operation to finish";
            return;
        }
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = host.GuardAsync(() => RunCoreAsync(set, debug, cancel, ready));
        _run = run;
        if (debug) await Task.WhenAny(run, ready.Task);
        else await run;
    }

    private async Task RunCoreAsync(LaunchSet set, bool debug, CancellationToken cancel, TaskCompletionSource ready)
    {
        if (host.Workspace is not { } workspace) return;
        var runnable = host.Projects.Where(project => project.IsExecutable).ToArray();
        var items = LaunchSetRules.Resolve(set, Path.GetDirectoryName(Path.GetFullPath(workspace.Path))!, runnable.Select(project => project.ProjectPath));
        if (LaunchSetRules.Validate(items) is [var problem, ..])
        {
            host.Status = $"{set.Name} cannot start: {problem}";
            return;
        }
        var (started, debugged) = LaunchSetRules.Plan(items, debug);
        WorkspaceProject ProjectOf(LaunchSetItem item) => runnable.First(project => Path.GetFullPath(project.ProjectPath).Equals(item.ProjectPath, StringComparison.OrdinalIgnoreCase));
        // A multi-target project with no framework in the set runs the framework the workspace evaluated it for.
        string? FrameworkOf(LaunchSetItem item) => item.Entry.TargetFramework ?? ProjectOf(item).TargetFramework;
        if (debugged is not null)
        {
            if (ProjectDiscovery.TargetsNetFramework(ProjectOf(debugged), debugged.Entry.TargetFramework))
            {
                host.Status = $"{debugged.Name} targets .NET Framework, which the bundled debugger cannot debug. Set it to Start without debugging in {set.Name}, or use Run without debugging (Ctrl+F5).";
                return;
            }
            if (host.Debugger.IsActive)
            {
                host.Status = "Stop the current debugger before starting another program.";
                return;
            }
            if (!await builds.EnsureDebuggerAsync()) return;
        }
        // The install prompt keeps the dispatcher running, so a build may have started behind it. Debugging keeps the command's
        // token only until everything has started (see RunAsync); the gate's own token, which Stop cancels, is there throughout.
        if (lifecycle.TryEnter(debug ? CancellationToken.None : cancel) is not { } lease)
        {
            host.Status = "Wait for the current workspace operation to finish";
            return;
        }
        var stop = CancellationTokenSource.CreateLinkedTokenSource(lease.Token);
        _stop = stop;
        var whileStarting = debug ? cancel.Register(stop.Cancel) : default;
        var debuggerStop = host.Debugger.StopCommand;
        var debugEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool stoppedByDebugger = false, debugging = false, stopDebuggee = false;
        void StopPressed(object? sender, PropertyChangedEventArgs e)
        {
            // Each Stop debugging sets a new execution task, also one that has finished at once, as Stop does with no session.
            if (e.PropertyName != nameof(IAsyncRelayCommand.ExecutionTask) || host.Debugger.StopCommand.ExecutionTask is null) return;
            stoppedByDebugger = true;
            stop.Cancel();
        }
        void DebuggerChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DebuggerViewModel.IsActive) && !host.Debugger.IsActive) debugEnded.TrySetResult();
        }
        var output = new BufferedBuildProgress(host.Dispatcher, batch => host.AppendOutput(string.Join(Environment.NewLine, batch.Select(entry => entry.Text))));
        var running = new List<(LaunchSetItem Item, Task<BuildResult> Exit)>();
        try
        {
            host.RequestTool(Workbenches.Output);
            host.Output = "";
            if (!await documents.SaveAllDocumentsAsync()) return;
            var configuration = host.Configuration;
            if (!await BuildAsync(workspace, started, configuration, stop.Token)) return;
            debuggerStop.PropertyChanged += StopPressed;
            host.Debugger.PropertyChanged += DebuggerChanged;
            foreach (var item in started)
            {
                if (stop.IsCancellationRequested) break;
                if (ReferenceEquals(item, debugged))
                {
                    debugging = await StartDebuggingAsync(item, configuration, FrameworkOf(item), stop.Token);
                    continue;
                }
                host.Status = $"Starting {item.Name}…";
                var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var request = new BuildRequest(item.ProjectPath, BuildOperation.Run, configuration, FrameworkOf(item), item.Entry.LaunchProfile,
                    SolutionPath: builds.SolutionPathFor(item.ProjectPath), NoBuild: true);
                var exit = plumbing().RunAsync(request, new EntryProgress(item.Name, output, first), stop.Token);
                running.Add((item, exit));
                // In order: the next project starts once this one's program is starting, or could not start.
                await Task.WhenAny(first.Task, exit);
            }
            whileStarting.Dispose();
            ready.TrySetResult();
            if (debugging && !host.Debugger.IsActive)
            {
                debugging = false;
                debugEnded.TrySetResult();
            }
            if (running.Count > 0) host.Status = "Running " + LaunchSetRules.Join(Names(running, debugging ? debugged : null));
            else if (debugging) host.Status = $"Debugging {debugged!.Name}";
            else if (!stop.IsCancellationRequested) host.Status = $"No project of {set.Name} started; Output says why";
            while (running.Count > 0)
            {
                var exits = running.Select(entry => (Task)entry.Exit);
                var done = await Task.WhenAny(debugging ? exits.Append(debugEnded.Task) : exits);
                string ended;
                if (done == debugEnded.Task)
                {
                    debugging = false;
                    ended = $"{debugged!.Name} is no longer being debugged";
                }
                else
                {
                    var finished = running.First(entry => entry.Exit == done);
                    running.Remove(finished);
                    output.Flush();
                    var how = await ExitedAsync(finished.Exit);
                    host.AppendOutput($"[{finished.Item.Name}] {how}");
                    ended = $"{finished.Item.Name} {how}";
                }
                if (stop.IsCancellationRequested) continue;
                var left = Names(running, debugging ? debugged : null);
                host.Status = left.Count == 0 ? ended : $"{ended} · still running: {LaunchSetRules.Join(left)}";
            }
            output.Flush();
            if (stop.IsCancellationRequested) host.Status = $"Stopped {set.Name}";
            else if (started.Count > 1 && !debugging) host.Status = $"Every project of {set.Name} has exited";
        }
        finally
        {
            whileStarting.Dispose();
            stopDebuggee = lease.Token.IsCancellationRequested && !stoppedByDebugger && debugging;
            debuggerStop.PropertyChanged -= StopPressed;
            host.Debugger.PropertyChanged -= DebuggerChanged;
            // Programs that were starting when an error ended the run must not outlive it unseen.
            if (running.Any(entry => !entry.Exit.IsCompleted))
            {
                stop.Cancel();
                await Task.WhenAll(running.Select(entry => entry.Exit)).ContinueWith(_ => { }, TaskScheduler.Default);
            }
            output.Dispose();
            _stop = null;
            stop.Dispose();
            lifecycle.EndOperation(lease);
        }
        // Stop and Cancel end the program being debugged as well; Shift+F5 has done that already.
        if (stopDebuggee && host.Debugger.IsActive) await host.Debugger.StopCommand.ExecuteAsync(null);
    }

    private static IReadOnlyList<string> Names(List<(LaunchSetItem Item, Task<BuildResult> Exit)> running, LaunchSetItem? debugged) =>
        (debugged is null ? [] : new[] { debugged.Name + " (debugging)" }).Concat(running.Select(entry => entry.Item.Name)).ToArray();

    private static async Task<string> ExitedAsync(Task<BuildResult> exit)
    {
        try
        {
            var result = await exit;
            return result.Cancelled ? "was stopped" : $"exited with code {result.ExitCode}";
        }
        catch (OperationCanceledException)
        {
            return "was stopped";
        }
        catch (Exception exception)
        {
            return "could not start: " + exception.Message;
        }
    }

    /// <summary>Builds the projects that are about to start, once, by the Build before running setting. False when nothing should start.</summary>
    private async Task<bool> BuildAsync(WorkspaceSnapshot workspace, IReadOnlyList<LaunchSetItem> started, string configuration, CancellationToken token)
    {
        if (host.BuildBeforeRun == BuildBeforeRun.Nothing) return true;
        var projects = started.Select(item => item.ProjectPath).ToArray();
        var solution = !workspace.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
        // One build of the solution's part that holds them, so a project they share is built once; or each alone, as chosen in Settings.
        IReadOnlyList<BuildRequest> requests = host.BuildBeforeRun == BuildBeforeRun.StartupProjectOnly
            ? projects.Select(path => builds.RequestFor(path, BuildOperation.Build, noDependencies: true)).ToArray()
            : solution && projects.Length > 1 ? [builds.RequestFor(workspace.Path, BuildOperation.Build) with { Projects = projects }]
            : projects.Select(path => builds.RequestFor(path, BuildOperation.Build)).ToArray();
        var names = LaunchSetRules.Join(started.Select(item => item.Name).ToArray());
        host.Status = host.BuildBeforeRun == BuildBeforeRun.StartupProjectOnly ? $"Building {names}, without the projects they reference…" : $"Building {names}…";
        using var progress = builds.CreateBuildProgress();
        foreach (var request in requests)
        {
            var result = await plumbing().RunAsync(request with { Configuration = configuration }, progress, token);
            progress.Flush();
            if (result.Cancelled)
            {
                host.Status = "Cancelled";
                return false;
            }
            if (result.ExitCode == 0) continue;
            host.Status = request.NoDependencies && ProjectBuilds.FailedForUnbuiltReference(result)
                ? $"Nothing was started: a project {Path.GetFileNameWithoutExtension(request.Path)} references has not been built yet. Build it once, or build references before running in Settings > Debugging."
                : $"Nothing was started: the build failed (exit {result.ExitCode})";
            return false;
        }
        return true;
    }

    /// <summary>Launches <paramref name="item"/> under the debugger; true when a session is running. A failure is reported and the others still start.</summary>
    private async Task<bool> StartDebuggingAsync(LaunchSetItem item, string configuration, string? framework, CancellationToken token)
    {
        host.Status = $"Starting {item.Name} with the debugger…";
        try
        {
            var launch = await plumbing().ResolveLaunchAsync(item.ProjectPath, configuration, framework, item.Entry.LaunchProfile, token);
            await plumbing().DebugAsync(new DebugLaunchConfiguration(launch.Program, launch.WorkingDirectory, launch.Arguments, launch.Environment), token);
            host.AppendOutput($"[{item.Name}] Started with the debugger; its output is in the Debugger pane.");
            return host.Debugger.IsActive;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (FileNotFoundException exception) when (host.BuildBeforeRun == BuildBeforeRun.Nothing && exception.FileName is { Length: > 0 } program)
        {
            host.AppendOutput($"[{item.Name}] " + ProjectBuilds.NoBuildToRun(item.ProjectPath, configuration, program));
            return false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            host.AppendOutput($"[{item.Name}] Could not start with the debugger: {exception.Message}");
            return false;
        }
    }

    /// <summary>One program's output, each line prefixed with its project's name. The first line says the program is starting.</summary>
    private sealed class EntryProgress(string name, IProgress<BuildOutputEvent> output, TaskCompletionSource first) : IProgress<BuildOutputEvent>
    {
        // A program's own output is not build diagnostics, which the Error List shows for the build alone.
        public void Report(BuildOutputEvent value)
        {
            output.Report(new BuildOutputEvent($"[{name}] {value.Text}", value.IsError));
            first.TrySetResult();
        }
    }
}
