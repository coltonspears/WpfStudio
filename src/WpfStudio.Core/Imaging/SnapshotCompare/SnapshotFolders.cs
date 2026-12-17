using System.Security.Cryptography;
using System.Text;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>Where a workspace keeps its approved view snapshots.</summary>
public enum SnapshotLocation
{
    /// <summary><c>&lt;project&gt;/Snapshots</c>, committed with the project.</summary>
    ProjectFolder,
    /// <summary><c>&lt;solution folder&gt;/Snapshots/&lt;project&gt;</c>, one folder for the whole solution.</summary>
    SolutionFolder,
    /// <summary>The WpfStudio data folder on this machine, never in the repository.</summary>
    DataFolder,
}

public static class SnapshotFolders
{
    public const string FolderName = "Snapshots";

    /// <summary>The folder that holds one project's snapshot pictures and their index.</summary>
    public static string Resolve(SnapshotLocation location, string projectDirectory, string projectName, string? solutionDirectory, string dataDirectory, string? workspacePath)
    {
        string project = SnapshotNaming.Safe(string.IsNullOrWhiteSpace(projectName) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(projectDirectory)) : projectName, out _);
        return location switch
        {
            SnapshotLocation.SolutionFolder => Path.Combine(solutionDirectory ?? projectDirectory, FolderName, project),
            SnapshotLocation.DataFolder => Path.Combine(dataDirectory, "view-snapshots", WorkspaceKey(workspacePath ?? projectDirectory), project),
            _ => Path.Combine(projectDirectory, FolderName),
        };
    }

    /// <summary>A short, stable name for a workspace's folder in the data folder.</summary>
    private static string WorkspaceKey(string workspacePath) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(workspacePath).ToUpperInvariant())))[..20];
}
