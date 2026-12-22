using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.GitRecover;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Core.Git;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools > Recover lost work… as the shell serves it. The window's model is created when the menu first binds to it and reads nothing
/// until it opens. Its Git commands run through the Git pane's own runner; its actions run as the Git pane's one Git action, so the
/// pane, its log and the open documents follow them as they follow the pane's own actions.
/// </summary>
public sealed partial class ShellViewModel : IGitRecoverHost
{
    public GitRecoverViewModel GitRecover => field ??= CreateGitRecover();

    private GitRecoverViewModel CreateGitRecover()
    {
        var recover = new GitRecoverViewModel(new GitRecoverService(Features.GitService), this);
        // The designer's native preview would cover the window; while it is open the flag is held, as for Publish.
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && recover.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        Messenger.Register<GitRecoverViewModel, WorkspaceChangedMessage>(recover, static (recipient, _) => recipient.WorkspaceChanged());
        return recover;
    }

    /// <summary>Tools > Recover lost work…: the reflog of the workspace's repository.</summary>
    [RelayCommand]
    private Task OpenGitRecoverAsync() => GuardAsync(async () =>
    {
        if (Workspace is null)
        {
            Status = "Open a solution or project to recover lost work from its repository";
            return;
        }
        await GitRecover.OpenAsync();
    });

    string? IGitRecoverHost.WorkspacePath => Workspace?.Path;

    async Task<GitRecoverOutcome> IGitRecoverHost.RunGitActionAsync(string label, Func<CancellationToken, Task<string>> action, bool changesWorkspaceFiles, bool saveFirst, CancellationToken cancellationToken)
    {
        // The Git pane refreshes after the action only once it has read the workspace's repository.
        if (!_gitToolOpened)
        {
            _gitToolOpened = true;
            await Features.Git.SetWorkspaceAsync(Workspace?.Path, cancellationToken);
        }
        IGitOperationHost git = Features.Git;
        GitRecoverOutcome? outcome = null;
        await git.MutateAsync(label, async token =>
        {
            try
            {
                if (saveFirst && !await git.SaveOpenDocumentsAsync(token))
                    throw new InvalidOperationException("Save or close the open documents first, so Git does not write over unsaved work.");
                var message = await action(token);
                outcome = new(GitRecoverOutcomeKind.Done, GitDiagnosticSanitizer.Redact(message));
                return message;
            }
            catch (OperationCanceledException)
            {
                outcome = new(GitRecoverOutcomeKind.Cancelled, "");
                throw;
            }
            catch (Exception exception)
            {
                // The Git pane shows and logs the failure too; the window shows it beside the action.
                outcome = new(GitRecoverOutcomeKind.Failed, GitDiagnosticSanitizer.Redact(exception.Message));
                throw;
            }
        }, cancellationToken, changesWorkspaceFiles);
        // Nothing ran: the pane's gate was held by another Git action.
        return outcome ?? new(GitRecoverOutcomeKind.Busy, "");
    }

    Task<bool> IGitRecoverHost.SaveOpenDocumentsAsync(CancellationToken cancellationToken) => ((IGitOperationHost)Features.Git).SaveOpenDocumentsAsync(cancellationToken);
    Task IGitRecoverHost.BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken) => ((IGitOperationHost)Features.Git).BeforeDiscardAsync(fullPaths, cancellationToken);
    Task<bool> IGitRecoverHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    bool IGitRecoverHost.CopyText(string text) => _clipboard.TrySetText(text);
    Task<GitCommitDetails> IGitRecoverHost.LoadCommitAsync(string root, string id, CancellationToken cancellationToken) => Features.GitService.GetCommitDetailsAsync(root, id, cancellationToken);

    Task<GitDiff> IGitRecoverHost.LoadCommitFileDiffAsync(string root, GitCommitDetails commit, GitCommitFile file, CancellationToken cancellationToken) =>
        Features.GitService.GetCommitFileDiffAsync(root, commit, file, cancellationToken);

    void IGitRecoverHost.ShowGitPane() => ToolRequested?.Invoke(Workbenches.Git);

    void IGitRecoverHost.OverlayChanged(bool open)
    {
        if (open) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
    }
}
