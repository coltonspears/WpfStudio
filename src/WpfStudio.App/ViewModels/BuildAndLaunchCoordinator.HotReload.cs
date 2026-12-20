using System.IO;
using WpfStudio.App.Features.HotReload;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Run;

namespace WpfStudio.App.ViewModels;

/// <summary>Run with Hot Reload: the startup project under dotnet watch, which applies saved C# edits to the running app.</summary>
internal sealed partial class BuildAndLaunchCoordinator
{
    /// <summary>
    /// Saves, then runs the startup project under dotnet watch until Stop. It holds the workspace gate the whole time, as Run
    /// does, so Stop (the toolbar's button, Shift+F5, Cancel running operation) ends dotnet watch, dotnet run and the app
    /// together. <see cref="HotReloadViewModel.RestartCommand"/> ends the current dotnet watch and starts a new one under the same gate.
    /// </summary>
    public Task RunWithHotReloadAsync(HotReloadViewModel hotReload, CancellationToken cancel) => host.GuardAsync(async () =>
    {
        if (host.Workspace == null) return;
        if (hotReload.IsRunning)
        {
            host.Status = "Hot Reload is already running. Stop it with Shift+F5 or the Stop button first.";
            return;
        }
        if (host.StartupProject is null)
        {
            host.Status = "Choose a startup project to run with Hot Reload";
            return;
        }
        if (lifecycle.TryEnter(cancel) is not { } lease)
        {
            host.Status = "Wait for the current workspace operation to finish";
            return;
        }
        host.RequestTool(Workbenches.Output);
        host.Output = "";
        try
        {
            if (!await documents.SaveAllDocumentsAsync()) return;
            if (host.StartupProject is not { } project) return;
            // Like Run, the chosen framework and launch profile belong to the startup project. dotnet watch always builds first.
            var request = RequestFor(project.ProjectPath, BuildOperation.Run, host.TargetFramework, host.LaunchProfile);
            var seen = new HashSet<WorkspaceDiagnostic>();
            var builds = new DotnetWatchBuildBoundaries();
            _buildDiagnostics.Clear();
            host.RefreshEditorDiagnostics();
            hotReload.Begin(project.Name);
            using var progress = new BufferedBuildProgress(host.Dispatcher, batch => AcceptWatchOutput(hotReload, batch, seen, builds));
            while (true)
            {
                using var restart = CancellationTokenSource.CreateLinkedTokenSource(lease.Token);
                hotReload.SetRestart(restart);
                host.Status = $"Running {project.Name} with Hot Reload. {hotReload.SaveHint}";
                BuildResult? result = null;
                host.AppRunStarting(project.ProjectPath);
                try
                {
                    result = await host.Build.WatchAsync(request, progress, restart.Token);
                }
                // Stopped or restarted before dotnet watch started: handled below like a cancelled run.
                catch (OperationCanceledException) when (restart.IsCancellationRequested) { }
                catch (Exception exception) when (exception is NotSupportedException or ArgumentException or FileNotFoundException)
                {
                    // A project dotnet watch cannot run: say why, without a stack trace.
                    host.AppendOutput(exception.Message);
                    host.Status = exception.Message;
                    return;
                }
                finally
                {
                    hotReload.SetRestart(null);
                }
                progress.Flush();
                if (lease.Token.IsCancellationRequested)
                {
                    host.Status = $"Stopped {project.Name} and Hot Reload";
                    return;
                }
                if (restart.IsCancellationRequested || result is null)
                {
                    host.AppendOutput($"Restarting {project.Name} with Hot Reload…");
                    hotReload.Restarted();
                    continue;
                }
                host.Status = result.ExitCode == 0 ? $"Hot Reload ended for {project.Name}" : $"Hot Reload ended for {project.Name} (dotnet watch exit {result.ExitCode}). See Output.";
                return;
            }
        }
        finally
        {
            hotReload.End();
            lifecycle.EndOperation(lease);
        }
    });

    /// <summary>
    /// Shows the batch in Output and the Error List, and folds it into the chip. The Error List holds the errors of the latest
    /// change or build only: each saved change, each start and each build after a wait for a save (a failed build fixed, say) begins it again.
    /// </summary>
    private void AcceptWatchOutput(HotReloadViewModel hotReload, IReadOnlyList<BuildOutputEvent> batch, HashSet<WorkspaceDiagnostic> seen, DotnetWatchBuildBoundaries builds)
    {
        host.AppendOutput(string.Join(Environment.NewLine, batch.Select(e => e.Text)));
        var now = DateTimeOffset.Now;
        var diagnosticsChanged = false;
        foreach (var entry in batch)
        {
            var line = DotnetWatchOutput.Classify(entry.Text);
            if (builds.StartsNewBuild(line) && _buildDiagnostics.Count > 0)
            {
                _buildDiagnostics.Clear();
                seen.Clear();
                diagnosticsChanged = true;
            }
            // As for a build, at most 2,000; Output keeps every line.
            if (entry.Diagnostic is { } diagnostic && seen.Count < 2000 && seen.Add(diagnostic))
            {
                _buildDiagnostics.Add(diagnostic);
                diagnosticsChanged = true;
            }
            hotReload.Accept(line, now);
        }
        if (diagnosticsChanged) host.RefreshEditorDiagnostics();
    }
}
