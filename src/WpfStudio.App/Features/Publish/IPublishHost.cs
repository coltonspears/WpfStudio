using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.App.Features.Publish;

/// <summary>
/// A publish to run: the arguments the dialog shows, and what to do once the operation gate is held and the documents are
/// saved but before <c>dotnet publish</c> starts (deleting the confirmed old files). <see cref="BeforeRunAsync"/> returns
/// false to stop there.
/// </summary>
public sealed record PublishRunRequest(string ProjectPath, string Label, IReadOnlyList<string> Arguments, Func<CancellationToken, Task<bool>> BeforeRunAsync)
{
    public string CommandLine => PublishCommandLine.Display(Arguments);
}

/// <summary>What the Publish dialog needs from the shell; the shell owns the operation gate, the documents, the Output pane and Problems.</summary>
public interface IPublishHost
{
    IReadOnlyList<WorkspaceProject> WorkspaceProjects { get; }
    WorkspaceProject? StartupProject { get; }
    /// <summary>The solution's configurations, as the Run toolbar lists them.</summary>
    IReadOnlyList<string> Configurations { get; }
    /// <summary>True while a build, run, load or another publish holds the operation gate.</summary>
    bool IsBusy { get; }
    /// <summary>Folders "Delete existing files first" never deletes from, nor from a folder holding them: the workspace's, the user's profile, the system's.</summary>
    IReadOnlyList<string> GuardedFolders { get; }
    Task<IReadOnlyList<PublishHistoryRecord>> LoadHistoryAsync(CancellationToken cancellationToken);
    Task SaveHistoryAsync(IReadOnlyList<PublishHistoryRecord> records);
    /// <summary>
    /// Saves unsaved documents the way Build does, holds the operation gate, runs <see cref="PublishRunRequest.BeforeRunAsync"/>
    /// and then the publish, with its output in the Output pane and its errors and warnings in Problems. Null when it did not start:
    /// another operation is running, saving was cancelled, or the step before it said stop. <paramref name="cancel"/> cancels it.
    /// </summary>
    Task<BuildResult?> PublishAsync(PublishRunRequest request, CancellationToken cancel);
    /// <summary>A profile was written: an editor showing it without edits of its own shows the new text.</summary>
    Task ProfileWrittenAsync(string path);
    void ShowProblems();
}
