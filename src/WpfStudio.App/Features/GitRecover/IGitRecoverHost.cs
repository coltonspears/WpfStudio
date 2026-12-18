using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.GitRecover;

/// <summary>How an action the window started ended.</summary>
public enum GitRecoverOutcomeKind { Done, Failed, Cancelled, Busy }

/// <param name="Message">What Git or the service said: the result when done, the reason when it failed.</param>
public sealed record GitRecoverOutcome(GitRecoverOutcomeKind Kind, string Message);

/// <summary>
/// What the Recover lost work window needs from the shell: the workspace, the Git pane's one way of running a Git action (its
/// operation gate, its log, and the refresh of the pane and the editors afterwards), the documents saved first, the copy kept
/// before Git discards a file, confirmations, the clipboard, and the commit-diff reads the Git pane's History tab uses.
/// </summary>
public interface IGitRecoverHost
{
    /// <summary>The open solution, solution filter or project file; null without one.</summary>
    string? WorkspacePath { get; }

    /// <summary>
    /// Runs <paramref name="action"/> as the Git pane's Git action: never at the same time as another, its output in the pane's log,
    /// the pane refreshed afterwards and, with <paramref name="changesWorkspaceFiles"/>, open documents reloaded. With
    /// <paramref name="saveFirst"/>, open documents are saved before it runs. <see cref="GitRecoverOutcomeKind.Busy"/> when another
    /// Git action was running, so this one did not start.
    /// </summary>
    Task<GitRecoverOutcome> RunGitActionAsync(string label, Func<CancellationToken, Task<string>> action, bool changesWorkspaceFiles, bool saveFirst, CancellationToken cancellationToken);

    /// <summary>False when open documents could not be saved, so Git must not touch their files.</summary>
    Task<bool> SaveOpenDocumentsAsync(CancellationToken cancellationToken);

    /// <summary>Called with the full paths of working files just before a hard reset overwrites them, so the shell can keep a copy.</summary>
    Task BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken);

    /// <summary>Asks the user to confirm; false when declined.</summary>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>False when the clipboard could not be written.</summary>
    bool CopyText(string text);

    /// <summary>The commit's message and changed files, as the Git pane's History tab reads them.</summary>
    Task<GitCommitDetails> LoadCommitAsync(string root, string id, CancellationToken cancellationToken);

    /// <summary>One file of <paramref name="commit"/> against its first parent, for the diff viewer.</summary>
    Task<GitDiff> LoadCommitFileDiffAsync(string root, GitCommitDetails commit, GitCommitFile file, CancellationToken cancellationToken);

    /// <summary>Brings the Git pane forward, where conflicts are resolved.</summary>
    void ShowGitPane();

    /// <summary>The window opened or closed; the designer's native preview must not cover it.</summary>
    void OverlayChanged(bool open);
}
