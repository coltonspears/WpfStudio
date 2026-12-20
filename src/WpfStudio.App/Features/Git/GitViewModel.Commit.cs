using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// Commit options: amend the last commit (refused for a pushed one unless confirmed), commit and push, reuse a recent message,
/// say why committing is not possible yet, undo the last commit, and fold staged changes into an earlier unpushed commit.
/// </summary>
public sealed partial class GitViewModel
{
    private const int RecentMessageCount = 20;
    private CancellationTokenSource? _amendLoad;
    private string? _messageBeforeAmend;
    private bool _quietAmend;

    public ObservableCollection<string> RecentMessages { get; } = [];
    public ObservableCollection<GitCommit> FixupTargets { get; } = [];

    /// <summary>The amend toggle: the next commit replaces the last one, with its message loaded into the box.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitActionText))]
    [NotifyPropertyChangedFor(nameof(CommitBlockedReason))]
    [NotifyPropertyChangedFor(nameof(CanCommitNow))]
    [NotifyPropertyChangedFor(nameof(AmendSummary))]
    public partial bool IsAmending { get; set; }

    /// <summary>The last commit as read when amending started; null until it is read or without commits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmendSummary))]
    [NotifyPropertyChangedFor(nameof(CommitBlockedReason))]
    [NotifyPropertyChangedFor(nameof(CanCommitNow))]
    [NotifyPropertyChangedFor(nameof(CommitAndPushBlockedReason))]
    public partial GitLastCommit? LastCommit { get; private set; }

    /// <summary>What the amended commit would hold: the last commit's files plus what is staged.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmendSummary))]
    public partial IReadOnlyList<GitCommitFile> AmendFiles { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsMessageHistoryOpen { get; set; }

    /// <summary>A message picked from <see cref="RecentMessages"/>; picking one puts it in the box.</summary>
    [ObservableProperty]
    public partial string? ReusedMessage { get; set; }

    [ObservableProperty]
    public partial bool IsFixupListOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FixupIntoCommand))]
    public partial GitCommit? FixupTarget { get; set; }

    public string CommitActionText => IsAmending ? "Amend last commit" : CommitButtonText;
    public bool CanCommitNow => CommitBlockedReason.Length == 0;

    /// <summary>Why the commit button is disabled, in words; empty when it is enabled.</summary>
    public string CommitBlockedReason
    {
        get
        {
            if (!HasRepository) return "Open a repository first.";
            if (IsBusy) return "Wait for the running Git action to finish.";
            if (ConflictCount > 0) return $"Resolve {ConflictCount} conflicted file{(ConflictCount == 1 ? "" : "s")} first.";
            if (IsAmending && HasOperation) return "Finish or abort the operation in progress before amending.";
            if (IsAmending && LastCommit is null) return "Reading the last commit…";
            if (!IsAmending && Staged.Count == 0) return "Stage at least one change.";
            if (string.IsNullOrWhiteSpace(CommitMessage)) return "Write a commit message.";
            return "";
        }
    }

    /// <summary>Why Commit and push is disabled when Commit is not; amending a pushed commit would need a force push.</summary>
    public string CommitAndPushBlockedReason => CommitBlockedReason.Length > 0 ? CommitBlockedReason
        : IsAmending && LastCommit?.PushedTo is { } remote ? $"The last commit is already on {remote}. Pushing an amended commit needs a force push, which WpfStudio never does."
        : "";

    public string AmendSummary
    {
        get
        {
            if (!IsAmending) return "";
            if (LastCommit is not { } last) return "Reading the last commit…";
            var text = $"Replaces \"{last.Subject}\". The amended commit will hold {AmendFiles.Count} file{(AmendFiles.Count == 1 ? "" : "s")}"
                + (AmendFiles.Count == 0 ? "." : ": " + string.Join(", ", AmendFiles.Take(6).Select(file => file.Path)) + (AmendFiles.Count > 6 ? $" and {AmendFiles.Count - 6} more." : "."));
            return last.PushedTo is { } remote ? text + $" It is already on {remote}: amending rewrites published history, and you will be asked to confirm." : text;
        }
    }

    partial void OnCommitMessageChanged(string value) => NotifyCommitState();

    partial void OnIsAmendingChanged(bool value)
    {
        if (_quietAmend) return;
        if (value)
        {
            _messageBeforeAmend = CommitMessage;
            LoadLastCommit(fillMessage: true);
        }
        else
        {
            _amendLoad?.Cancel();
            if (LastCommit is { } last && CommitMessage == last.Message)
            {
                CommitMessage = _messageBeforeAmend ?? "";
            }
            LastCommit = null;
            AmendFiles = [];
        }
        NotifyCommitState();
    }

    partial void OnIsMessageHistoryOpenChanged(bool value)
    {
        if (!value || RepositoryRoot is not { } root) return;
        ReusedMessage = null;
        LoadListAsync(() => _service.GetRecentMessagesAsync(root, RecentMessageCount), RecentMessages).Forget();
    }

    partial void OnReusedMessageChanged(string? value)
    {
        if (value is not null) CommitMessage = value;
    }

    partial void OnIsFixupListOpenChanged(bool value)
    {
        if (!value || RepositoryRoot is not { } root) return;
        LoadListAsync(() => _service.GetUnpushedCommitsAsync(root, 30), FixupTargets).Forget();
    }

    /// <summary>Fills a dropdown's list from a read that does not take the pane's one Git action; a failure shows as the error.</summary>
    private async Task LoadListAsync<T>(Func<Task<IReadOnlyList<T>>> read, ObservableCollection<T> target)
    {
        var version = _workspaceVersion;
        try
        {
            var items = await read();
            if (version == _workspaceVersion) Replace(target, items);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
    }

    /// <summary>Reads the last commit and what amending would make of it, cancelling an older read.</summary>
    private void LoadLastCommit(bool fillMessage)
    {
        _amendLoad?.Cancel();
        if (RepositoryRoot is not { } root) return;
        var load = _amendLoad = new CancellationTokenSource();
        LoadLastCommitCoreAsync(root, fillMessage, load).Forget();
    }

    private async Task LoadLastCommitCoreAsync(string root, bool fillMessage, CancellationTokenSource load)
    {
        try
        {
            var last = await _service.GetLastCommitAsync(root, load.Token);
            var files = last is null ? [] : await _service.GetAmendedFilesAsync(root, last, load.Token);
            if (load.IsCancellationRequested || !IsAmending) return;
            if (last is null)
            {
                Error = "There is no commit to amend yet.";
                _quietAmend = true;
                IsAmending = false;
                _quietAmend = false;
                NotifyCommitState();
                return;
            }
            // The last commit is set last: it is what says the read is done, so whoever sees it set also sees the files and
            // the message that came with it.
            AmendFiles = files;
            if (fillMessage) CommitMessage = last.Message;
            LastCommit = last;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (!load.IsCancellationRequested) Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_amendLoad, load)) _amendLoad = null;
            load.Dispose();
        }
    }

    /// <summary>After a refresh: what amending would hold may have changed with the index.</summary>
    private void ApplyCommitOptions()
    {
        if (IsAmending && !IsBusy) LoadLastCommit(fillMessage: false);
        NotifyCommitState();
    }

    private void NotifyCommitState()
    {
        OnPropertyChanged(nameof(CommitActionText));
        NotifyCommitCommands();
    }

    private void NotifyCommitCommands()
    {
        foreach (var command in new IRelayCommand[] { CommitChangesCommand, CommitAndPushCommand, UndoLastCommitCommand, FixupIntoCommand })
        {
            command.NotifyCanExecuteChanged();
        }
        OnPropertyChanged(nameof(CommitBlockedReason));
        OnPropertyChanged(nameof(CanCommitNow));
        OnPropertyChanged(nameof(CommitAndPushBlockedReason));
    }

    private bool CanCommitAndPush() => CommitAndPushBlockedReason.Length == 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCommitNow))]
    private Task CommitChangesAsync(CancellationToken cancel) => CommitWithOptionsAsync(push: false, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCommitAndPush))]
    private Task CommitAndPushAsync(CancellationToken cancel) => CommitWithOptionsAsync(push: true, cancel);

    private async Task CommitWithOptionsAsync(bool push, CancellationToken cancel)
    {
        var amend = IsAmending;
        var committed = false;
        await MutateAsync(amend ? "Amend last commit" : "Commit staged changes", async token =>
        {
            var root = RepositoryRoot!;
            if (amend)
            {
                // Read again: the commit may have been pushed since the toggle was set.
                var last = await _service.GetLastCommitAsync(root, token) ?? throw new InvalidOperationException("There is no commit to amend.");
                if (last.PushedTo is { } remote)
                {
                    if (push) throw new InvalidOperationException($"\"{last.Subject}\" is already on {remote}. Pushing an amended commit needs a force push, which WpfStudio never does.");
                    if (!await ConfirmAsync("Amend a pushed commit?", $"\"{last.Subject}\" is already on {remote}.\n\nAmending it rewrites published history: the branch can then only be pushed with a force push, and anyone who pulled the commit has to repair their copy.\n\nAmend it anyway?"))
                        throw new OperationCanceledException();
                }
            }
            var output = await _service.CommitAsync(root, CommitMessage, amend, token);
            committed = true;
            _quietAmend = true;
            try
            {
                IsAmending = false;
            }
            finally
            {
                _quietAmend = false;
            }
            LastCommit = null;
            AmendFiles = [];
            CommitMessage = "";
            return output;
        }, cancel);
        if (committed && push) await PushAsync(cancel);
    }

    // ------------------------------------------------------------------ Undo and fix up

    private bool CanUndoLastCommit() => CanOperate() && !HasOperation && CommitHistory.History.Count > 1;

    /// <summary>Moves the branch back one commit, keeping its changes staged and its message in the box. Refused for a pushed commit.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUndoLastCommit))]
    private Task UndoLastCommitAsync(CancellationToken cancel) => MutateAsync("Undo last commit", async token =>
    {
        var (output, message) = await _service.UndoLastCommitAsync(RepositoryRoot!, token);
        if (string.IsNullOrWhiteSpace(CommitMessage)) CommitMessage = message;
        var subject = message.Split('\n', 2)[0].TrimEnd('\r');
        return $"Undid \"{subject}\". Its changes are staged and its message is back in the commit box." + (output.Length > 0 ? "\n" + output : "");
    }, cancel);

    private bool CanFixup() => CanOperate() && !HasOperation && Staged.Count > 0 && FixupTarget is not null;

    /// <summary>Folds the staged changes into the chosen unpushed commit and rewrites the commits after it, without an editor.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFixup))]
    private Task FixupIntoAsync(CancellationToken cancel)
    {
        var target = FixupTarget!;
        return MutateOfferingStashAsync($"Fix up {target.ShortId}", async token =>
        {
            if (!await ConfirmAsync("Fold staged changes into an earlier commit?", $"The staged changes become part of {target.ShortId} \"{target.Subject}\", and the commits after it are rewritten. None of them is on a remote.\n\nUnstaged changes are put aside and restored afterwards."))
                throw new OperationCanceledException();
            var output = await _service.FixupAsync(RepositoryRoot!, target.Id, token);
            FixupTarget = null;
            return output;
        }, cancel, save: true, changesWorkspaceFiles: true);
    }
}
