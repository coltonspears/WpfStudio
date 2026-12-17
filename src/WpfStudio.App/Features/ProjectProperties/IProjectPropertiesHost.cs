using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.ProjectProperties;

/// <summary>What the project properties overlay needs from the shell.</summary>
public interface IProjectPropertiesHost : IWorkbenchHost
{
    /// <summary>The projects of the open workspace, as Solution Explorer lists them.</summary>
    IReadOnlyList<WorkspaceProject> WorkspaceProjects { get; }
    /// <summary>The configuration the Run toolbar has chosen, used for Publish.</summary>
    string ActiveConfiguration { get; }
    /// <summary>Shows the changes in the change review; true when the user applies them.</summary>
    Task<bool> ReviewProjectChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings);
    /// <summary>True when the file is open in an editor with edits that are not saved, which a write to disk would lose.</summary>
    bool HasUnsavedEdits(string path);
    /// <summary>Called after the files were written: reloads open editors of them, the project model, and the Run toolbar's launch profiles.</summary>
    Task ProjectFilesWrittenAsync(string projectPath, IReadOnlyList<string> paths, bool launchProfilesChanged);
    /// <summary>The full names of the types in the project that declare a Main method, as far as the language service knows them.</summary>
    Task<IReadOnlyList<string>> FindStartupObjectsAsync(string projectPath, CancellationToken cancellationToken);
    /// <summary>Runs dotnet with these arguments in a Terminal tab and shows it.</summary>
    Task RunDotNetInTerminalAsync(string title, string workingDirectory, IReadOnlyList<string> arguments);
    /// <summary>Opens the project file in an editor, for what this page cannot change.</summary>
    Task EditProjectFileAsync(string projectPath);
}
