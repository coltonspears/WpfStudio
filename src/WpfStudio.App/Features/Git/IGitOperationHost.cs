using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// What the Git tools (history, conflict resolver) need from the view model that owns the repository: its state, and
/// its one busy-guarded way of running Git, so an action in one tool cannot overlap another's.
/// </summary>
public interface IGitOperationHost
{
    string? RepositoryRoot { get; }
    string Branch { get; }
    GitRemote? Remote { get; }
    /// <summary>A repository is open and no Git action is running.</summary>
    bool CanOperate { get; }
    /// <summary>Changes when another workspace opens; an answer for an older version is stale.</summary>
    int WorkspaceVersion { get; }
    void ReportStatus(string status);
    void ReportError(string error);
    /// <summary>Runs a read as the one Git action, reporting a failure; does nothing while another action runs.</summary>
    Task RunAsync(string label, Func<CancellationToken, Task> action, CancellationToken cancel);
    /// <summary>As <see cref="RunAsync"/> for an action that changes the repository: logs its output and refreshes afterwards.</summary>
    Task MutateAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool changesWorkspaceFiles);
    /// <summary>False when open documents could not be saved, so Git must not touch their files.</summary>
    Task<bool> SaveOpenDocumentsAsync(CancellationToken cancellationToken);
    void OpenFile(string path);
    void OpenUrl(string url);
    void ShowHistoryTab();
    /// <summary>As the other MutateAsync, saving open documents first when <paramref name="save"/> is set. A refusal because of local
    /// changes offers Stash and retry.</summary>
    Task MutateAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool changesWorkspaceFiles, bool save);
    /// <summary>Asks the user to confirm a destructive or risky action; false when declined or when there is no one to ask.</summary>
    Task<bool> ConfirmAsync(string title, string message);
    /// <summary>
    /// Called with the full paths of working files just before Git overwrites or removes them (discard, hard reset), so the shell can
    /// keep a copy. Every such action goes through here.
    /// </summary>
    Task BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken);
    /// <summary>Opens the Compare tab: <paramref name="reference"/> (a branch, tag or commit) against the working tree, optionally one file.</summary>
    void ShowCompare(string reference, string? path);
    /// <summary>Local branches, remote branches and tags as the last refresh read them.</summary>
    IReadOnlyList<WpfStudio.Core.Git.GitRefInfo> Refs { get; }
    /// <summary>Where the host sends <see cref="GitRepositoryChangedMessage"/> when its repository, branch or busy state changes.</summary>
    IMessenger Messenger { get; }
}
