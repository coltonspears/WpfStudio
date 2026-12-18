using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.AppLogs;
using WpfStudio.Contracts;
using WpfStudio.Core.AppLogs;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Debug › App logs… as the shell serves it: the overlay, built the first time it opens, its host, the log tools' view of the shell,
/// and when WpfStudio last started each project's app, which This run filters from.
/// </summary>
public sealed partial class ShellViewModel : IAppLogsHost, IAgentAppLogShell
{
    private readonly Dictionary<string, DateTimeOffset> _appRunStarts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The app logs overlay; null until it is first opened.</summary>
    public AppLogsViewModel? AppLogs { get; private set; }

    /// <summary>Debug › App logs…</summary>
    [RelayCommand]
    private Task OpenAppLogsAsync() => GuardAsync(() =>
    {
        if (AppLogs is null)
        {
            var logs = AppLogs = new(this);
            OnPropertyChanged(nameof(AppLogs));
            // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
            Designer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(Designer.IsOverlayOpen) && logs.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
            };
        }
        return AppLogs.OpenAsync();
    });

    void IBuildAndLaunchHost.AppRunStarting(string projectPath)
    {
        _appRunStarts[projectPath] = DateTimeOffset.Now;
        AppLogs?.RunStarted();
    }

    private DateTimeOffset? AppRunStartedAt(string projectPath) => _appRunStarts.TryGetValue(projectPath, out var started) ? started : null;

    /// <summary>Where the project's app is built, from the evaluated output path; the search falls back to bin when it is not there yet.</summary>
    private AppLogProjectInfo AppLogProjectInfoOf(WorkspaceProject project) =>
        new(project.ProjectPath, project.AssemblyName ?? project.Name, project.OutputPath is { Length: > 0 } output ? Path.GetDirectoryName(output) : null, Configuration);

    private string? AppLogSolutionDirectory => Workspace?.Path is { Length: > 0 } path ? (Directory.Exists(path) ? path : Path.GetDirectoryName(path)) : null;

    // ------------------------------------------------------------------ IAppLogsHost

    IReadOnlyList<AppLogProjectChoice> IAppLogsHost.AppLogProjects() =>
        [.. Projects.OrderByDescending(project => ReferenceEquals(project, StartupProject)).ThenBy(project => project.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(project => new AppLogProjectChoice(project.Name, AppLogProjectInfoOf(project)))];

    DateTimeOffset? IAppLogsHost.AppRunStarted(string projectPath) => AppRunStartedAt(projectPath);
    string? IAppLogsHost.ActiveLogDocument => ActiveDocument?.State.Path is { } path && AppLogsViewModel.IsLogFile(path) ? path : null;
    string? IAppLogsHost.SolutionDirectory => AppLogSolutionDirectory;
    IEnumerable<string> IAppLogsHost.SolutionFiles() => Projects.SelectMany(project => project.Files).Select(file => file.Path);
    CancellationToken IAppLogsHost.Lifetime => _lifetime.Token;

    Task<string?> IAppLogsHost.BrowseAppLogAsync(string? initialDirectory) =>
        _files.OpenFileAsync("Open a log file", "Log files (*.log;*.clef;*.json;*.jsonl;*.ndjson;*.txt)|*.log;*.clef;*.json;*.jsonl;*.ndjson;*.txt|All files (*.*)|*.*", initialDirectory);

    Task IAppLogsHost.ShowAppLogSourceAsync(string path, int line) => NavigateAsync(path, line, 1);
    bool IAppLogsHost.CopyAppLogText(string text) => _clipboard.TrySetText(text);
    void IAppLogsHost.ShowStatus(string status) => Status = status;
    void IAppLogsHost.ReportFault(Exception fault) => ReportBackgroundFault(fault);

    void IAppLogsHost.AppLogsOpenChanged(bool isOpen)
    {
        UpdateDesignerOverlay();
        if (isOpen) Designer.IsOverlayOpen = true;
    }

    // ------------------------------------------------------------------ IAgentAppLogShell

    async Task<AppLogSources> IAgentAppLogShell.AppLogsForAgentAsync(string? project, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException("Nothing is open in WpfStudio. Open the solution first: the log tools find the logs of its projects.");
        var chosen = project is null
            ? StartupProject ?? throw new InvalidOperationException($"The solution has no startup project. Pass the project's name: {AgentLogNames(Projects.Select(p => p.Name))}.")
            : AgentLogProject(project);
        var info = AppLogProjectInfoOf(chosen);
        var started = AppRunStartedAt(chosen.ProjectPath);
        var found = await Task.Run(() => AppLogDiscovery.Find(info, started, token), token);
        return new(chosen.Name, AppLogSolutionDirectory, found, started);
    }

    /// <summary>A project by its name, its file name or its path.</summary>
    private WorkspaceProject AgentLogProject(string wanted)
    {
        var named = Projects.Where(p => p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p.ProjectPath).Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.ProjectPath, wanted, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (named.Length == 1) return named[0];
        if (named.Length > 1) throw new InvalidOperationException($"{named.Length} projects are named '{wanted}'. Pass the path of the one you mean: {AgentLogNames(named.Select(p => p.ProjectPath))}.");
        throw new InvalidOperationException($"No project of the open solution is named '{wanted}'. Its projects are: {AgentLogNames(Projects.Select(p => p.Name))}.");
    }

    /// <summary>The first 20 names, and how many more there are.</summary>
    private static string AgentLogNames(IEnumerable<string> names)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(20)) + (all.Count > 20 ? $" and {all.Count - 20} more" : "");
    }
}
