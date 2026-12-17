using System.Security.Cryptography;
using System.Text;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>Where a workspace keeps its approved view snapshots.</summary>
public enum SnapshotLocation
{
    /// <summary><c>&lt;project folder&gt;/Snapshots</c>, committed with the project.</summary>
    ProjectFolder,
    /// <summary><c>&lt;solution folder&gt;/Snapshots/&lt;project folder relative to it&gt;</c>, one folder for the whole solution.</summary>
    SolutionFolder,
    /// <summary>The WpfStudio data folder on this machine, never in the repository.</summary>
    DataFolder,
}

public static class SnapshotFolders
{
    public const string FolderName = "Snapshots";

    /// <summary>
    /// The folder that holds one project's snapshot pictures and their index. Outside the project folder, a project is
    /// known by its folder's path relative to the solution folder, so that two projects in folders of the same name
    /// (src/App and tests/App) do not share pictures.
    /// </summary>
    public static string Resolve(SnapshotLocation location, string projectDirectory, string? solutionDirectory, string dataDirectory, string? workspacePath)
    {
        projectDirectory = Path.GetFullPath(projectDirectory);
        string root = Path.GetFullPath(solutionDirectory ?? projectDirectory);
        return location switch
        {
            SnapshotLocation.SolutionFolder => Path.Combine(root, FolderName, ProjectKey(root, projectDirectory)),
            SnapshotLocation.DataFolder => Path.Combine(dataDirectory, "view-snapshots", WorkspaceKey(workspacePath ?? root), ProjectKey(root, projectDirectory)),
            _ => Path.Combine(projectDirectory, FolderName),
        };
    }

    private static string ProjectKey(string root, string projectDirectory)
    {
        string relative = Path.GetRelativePath(root, projectDirectory).Replace('\\', '/');
        bool outside = Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal);
        string[] parts = outside || relative == "." ? [Path.GetFileName(Path.TrimEndingDirectorySeparator(projectDirectory))] : relative.Split('/');
        return Path.Combine(parts.Select(part => SnapshotNaming.Safe(part, out _)).ToArray());
    }

    /// <summary>A short, stable name for a workspace's folder in the data folder.</summary>
    private static string WorkspaceKey(string workspacePath) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20];
}
