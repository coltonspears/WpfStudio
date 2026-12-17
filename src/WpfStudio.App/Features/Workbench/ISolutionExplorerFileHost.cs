using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// What Solution Explorer's file and project commands need from the shell: the editors that must follow a rename or
/// close on a delete, the reviewed write of a project file, the language worker's rename, and the dotnet command line.
/// </summary>
public interface ISolutionExplorerFileHost : ISolutionExplorerHost
{
    IFileDialogService Files { get; }
    IRecycleBin RecycleBin { get; }
    /// <summary>The SDK the workspace loaded with, which keys the cached list of project templates.</summary>
    string? SdkVersion { get; }
    /// <summary>True when the file is open in a tab with edits that are not saved.</summary>
    bool IsDocumentModified(string path);
    /// <summary>The project file's text as it is on disk. Throws when its tab holds unsaved edits, which a reviewed edit would otherwise write out with it.</summary>
    Task<string> ReadProjectFileAsync(string projectPath);
    /// <summary>
    /// Shows the changes for review and, when accepted, applies them to the editors' text; with <paramref name="save"/>
    /// the changed files are saved as well, as a project file must be before the project model reads it. False when declined.
    /// <paramref name="beforeApply"/> runs once the changes are accepted and before they are applied; when it returns false
    /// nothing is applied and the result is false. When saving fails, the buffers are put back as they were and the
    /// exception says so.
    /// </summary>
    Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes, bool save, Func<Task<bool>>? beforeApply = null);
    /// <summary>Renames the type declared at the file through the language worker and the change review; false when nothing was renamed.</summary>
    Task<bool> RenameTypeAsync(string path, string typeName, string newName);
    /// <summary>Takes back the edits of the last type rename that succeeded, when the file rename it belonged to could not complete. Null when undone, else why not.</summary>
    Task<string?> UndoTypeRenameAsync();
    /// <summary>Moves the tabs of moved files to their new paths, in the same place among the tabs and with their unsaved text.</summary>
    Task FollowMovesAsync(IReadOnlyList<FileMove> moves);
    /// <summary>Closes the tabs of these files, and of files in these folders, without asking: the caller asked already.</summary>
    Task CloseDocumentsAsync(IReadOnlyList<string> paths);
    /// <summary>Opens a file with the caret at <paramref name="offset"/>.</summary>
    Task OpenAtAsync(string path, int offset);
    /// <summary>Files were added, removed or renamed on disk: the project model and the language worker read them again.</summary>
    void ProjectFilesChanged(string status);
    /// <summary>Runs <c>dotnet</c> with the arguments and returns its output; with <paramref name="showOutput"/> the output goes to the Output pane too. Throws with the output's last lines when it fails.</summary>
    Task<string> RunDotNetAsync(string title, IReadOnlyList<string> arguments, string workingDirectory, bool showOutput = true);
    /// <summary>Loads the workspace again, as after projects were added to or removed from the solution.</summary>
    Task ReloadWorkspaceAsync();
    /// <summary>The installed SDK and runtime versions, for the target framework list of a new project.</summary>
    Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Runtimes)> ReadInventoryAsync(string directory);
    /// <summary>Opens a terminal tab in the folder.</summary>
    Task OpenTerminalAsync(string directory);
}
