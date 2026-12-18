using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.UserSecrets;

/// <summary>
/// What the user secrets overlay needs from the shell. Nothing passed through it holds a secret value: statuses and errors
/// name keys and files only, and only appsettings and project file changes go to the change review.
/// </summary>
public interface IUserSecretsHost : IWorkbenchHost
{
    /// <summary>The projects of the open workspace, as Solution Explorer lists them.</summary>
    IReadOnlyList<WorkspaceProject> WorkspaceProjects { get; }
    /// <summary>Shows the changes in the change review; true when the user applies them.</summary>
    Task<bool> ReviewChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings);
    /// <summary>True when the file is open in an editor with edits that are not saved, which a write to disk would lose.</summary>
    bool HasUnsavedEdits(string path);
    /// <summary>Called after files were written: open editors of them show the new text, and the project model reloads when <paramref name="projectPath"/> is given.</summary>
    Task FilesWrittenAsync(string? projectPath, IReadOnlyList<string> paths);
}
