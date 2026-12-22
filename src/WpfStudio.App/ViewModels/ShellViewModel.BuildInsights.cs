using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.BuildInsights;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Build › Build with timing report: the workspace's normal Build (or Rebuild), with its scope, saving, Output, Problems and
/// Cancel, run inside <see cref="BuildService.TimeNextBuild"/> so that its MSBuild process also writes a performance
/// summary. The summary is read into a report that the <see cref="BuildInsightsViewModel"/> overlay shows. A normal Build
/// never passes through here.
/// </summary>
public sealed partial class ShellViewModel : IBuildInsightsHost
{
    private BuildInsightsViewModel? _buildInsights;

    /// <summary>The timing report overlay. Made when first asked for; it reads nothing until a timed build ends.</summary>
    public BuildInsightsViewModel BuildInsights => _buildInsights ??= CreateBuildInsights();

    private BuildInsightsViewModel CreateBuildInsights()
    {
        // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && _buildInsights?.IsOpen == true && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(IsBusy)) return;
            BuildWithTimingReportCommand.NotifyCanExecuteChanged();
            RebuildWithTimingReportCommand.NotifyCanExecuteChanged();
        };
        return new(this);
    }

    /// <summary>Build › Build with timing report.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))]
    private Task BuildWithTimingReportAsync(CancellationToken cancel) => RunTimedBuildAsync(BuildOperation.Build, cancel);

    /// <summary>Build › Rebuild with timing report.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))]
    private Task RebuildWithTimingReportAsync(CancellationToken cancel) => RunTimedBuildAsync(BuildOperation.Rebuild, cancel);

    /// <summary>Opens the last timed build of the workspace again.</summary>
    [RelayCommand]
    private Task ShowTimingReportAsync() => GuardAsync(async () =>
    {
        if (Workspace is not { } workspace)
        {
            Status = "Open a solution or project first";
            return;
        }
        if (!await BuildInsights.ShowLatestAsync(workspace.Path)) Status = "No timed build yet. Use Build > Build with timing report.";
    });

    private Task RunTimedBuildAsync(BuildOperation operation, CancellationToken cancel) => GuardAsync(async () =>
    {
        if (Workspace is not { } workspace)
        {
            Status = "Open a solution or project to build it with a timing report";
            return;
        }
        if (IsBusy)
        {
            Status = "Wait for the current workspace operation to finish";
            return;
        }
        var log = Path.Combine(Path.GetTempPath(), $"WpfStudio-BuildInsight-{Guid.NewGuid():N}.txt");
        var started = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        // Read before the build: a model refresh after it may swap the workspace.
        var configuration = Configuration;
        var scope = BuildInsightScope(workspace);
        var scopeKey = BuildInsightScopeKey.For(workspace.Path, workspace.Projects.Select(project => project.ProjectPath));
        var references = BuildInsightReferences(workspace);
        string text;
        bool cancelled;
        try
        {
            using (var capture = BuildService.TimeNextBuild(log))
            {
                await BuildAndLaunch.RunBuildAsync(operation, cancel);
                clock.Stop();
                // Nothing was built: saving was declined, or another operation had started.
                if (!capture.Started) return;
                cancelled = capture.Cancelled;
            }
            text = await ReadBuildInsightLogAsync(log);
        }
        finally
        {
            DeleteBuildInsightLog(log);
        }
        var run = new BuildInsightRun(workspace.Path, scope, configuration, operation.ToString(), started, clock.Elapsed, cancelled, references, scopeKey);
        var report = await Task.Run(() => BuildInsightLogReader.Read(text, run), _lifetime.Token);
        await BuildInsights.ShowNewAsync(report);
    });

    /// <summary>What a build of the workspace covers, for people: the workspace file, and how much of a solution is loaded. Which projects are loaded is in the scope key.</summary>
    private static string BuildInsightScope(WorkspaceSnapshot workspace) =>
        Path.GetFileName(workspace.Path) + (workspace.SolutionProjects is { } all && LoadedProjects.Unloaded(workspace).Count > 0
            ? $" ({LoadedProjects.Describe(LoadedProjects.InSolution(workspace).Count, all.Count, "loaded")})" : "");

    /// <summary>Each loaded project's project references, which MSBuild does not log at the verbosity the timing uses.</summary>
    private static Dictionary<string, IReadOnlyList<string>> BuildInsightReferences(WorkspaceSnapshot workspace) =>
        workspace.Projects.GroupBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key,
            group => (IReadOnlyList<string>)[.. group.SelectMany(project => project.Dependencies ?? []).Where(dependency => dependency.Kind == "Project" && dependency.Path is { Length: > 0 }).Select(dependency => dependency.Path!)],
            StringComparer.OrdinalIgnoreCase);

    /// <summary>The log as MSBuild left it; none when the process could not write one (it did not start, or was stopped at once).</summary>
    private static async Task<string> ReadBuildInsightLogAsync(string path)
    {
        try
        {
            return File.Exists(path) ? await File.ReadAllTextAsync(path) : "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static void DeleteBuildInsightLog(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Left in the temporary folder.
    }

    IClipboardService IBuildInsightsHost.Clipboard => _clipboard;
    IFileDialogService IBuildInsightsHost.Files => _files;
    string IBuildInsightsHost.BuildInsightsDirectory => Path.Combine(_paths.DataDirectory, "build-insights");
    void IBuildInsightsHost.ReportStatus(string status) => Status = status;
    Task IBuildInsightsHost.GuardAsync(Func<Task> action) => GuardAsync(action);

    void IBuildInsightsHost.BuildInsightsOpenChanged()
    {
        if (BuildInsights.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }

    async Task IBuildInsightsHost.ShowProjectAsync(string projectPath)
    {
        // A project of the tree is one of the roots, or a child of the solution root, as Solution Explorer lays them out.
        foreach (var root in Explorer.Nodes)
            foreach (var node in root.Kind == ExplorerNodeKind.Solution ? root.Children.AsEnumerable() : [root])
                if (node.Kind == ExplorerNodeKind.Project && node.ProjectPath is { } path && path.Equals(projectPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (root != node) root.IsExpanded = true;
                    node.IsSelected = true;
                    ToolRequested?.Invoke(Workbenches.Explorer);
                    Status = node.Name + " is selected in Solution Explorer";
                    return;
                }
        if (File.Exists(projectPath)) await OpenDocumentAsync(projectPath);
        else Status = "The project file is no longer there: " + projectPath;
    }
}
