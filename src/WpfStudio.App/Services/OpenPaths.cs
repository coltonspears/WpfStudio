using System.IO;
using WpfStudio.App.Features.GitClone;
using WpfStudio.Core.Session;
using WpfStudio.Workspace;

namespace WpfStudio.App.Services;

/// <summary>What to do with files and folders dropped on the window or named on the command line.</summary>
/// <param name="Workspace">The solution or project to open, or null to stay with the one that is open.</param>
/// <param name="Files">The files to open in tabs.</param>
/// <param name="Note">What was left out and why; empty when nothing was.</param>
internal sealed record OpenPaths(string? Workspace, IReadOnlyList<string> Files, string Note)
{
    /// <summary>
    /// The first solution or project is opened as the workspace, and the nearest one inside a folder. One that is open already, or
    /// is a project of what is open, opens as text like any other file. Reads the disk: call it away from the UI thread.
    /// </summary>
    public static OpenPaths Plan(IEnumerable<string> paths, string? openWorkspace, IReadOnlyCollection<string> openProjects)
    {
        string? workspace = null;
        var files = new List<string>();
        var notes = new List<string>();
        foreach (var path in paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(path))
            {
                if (GitCloneViewModel.FindWorkspaces(path) is not [var nearest, ..]) notes.Add($"There is no solution or project in {Path.GetFileName(path)}.");
                else if (workspace is null && !IsOpen(nearest.Path)) workspace = nearest.Path;
            }
            else if (!File.Exists(path)) notes.Add($"{Path.GetFileName(path)} was not found.");
            else if (workspace is null && ProjectDiscovery.IsWorkspaceFile(path) && !IsOpen(path)) workspace = path;
            else files.Add(path);
        }
        if (files.Count > SessionPlanner.MaxTabs)
        {
            notes.Add($"Opened the first {SessionPlanner.MaxTabs} of {files.Count} files.");
            files.RemoveRange(SessionPlanner.MaxTabs, files.Count - SessionPlanner.MaxTabs);
        }
        return new(workspace, files, string.Join(" ", notes));

        bool IsOpen(string path) => string.Equals(path, openWorkspace, StringComparison.OrdinalIgnoreCase) || openProjects.Contains(path, StringComparer.OrdinalIgnoreCase);
    }
}
