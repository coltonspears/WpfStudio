using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// What daily work needs beyond commit and sync: confirmations, the Recycle Bin, the before-discard hook, the Branches, Stashes and
/// Compare tabs, the Pull mode, and Stash and retry when local changes block an action.
/// </summary>
public sealed partial class GitViewModel
{
    public const int StashesTab = 2, BranchesTab = 3, CompareTab = 4;

    private sealed record StashRetry(string Label, Func<CancellationToken, Task<string>> Action, bool Save, bool ChangesWorkspaceFiles);
    private StashRetry? _stashRetry;
    private IReadOnlyList<GitRefInfo> _refs = [];
    private GitBranchesViewModel? _branchManager;
    private GitCompareViewModel? _compare;
    private bool _applyingDaily;

    /// <summary>Asks before every destructive action. Without it those actions are refused, never run unasked.</summary>
    public IUserDialogService? Dialogs { get; init; }
    /// <summary>Where discarded untracked and new files go.</summary>
    public IGitRecycleBin RecycleBin { get; set; } = WindowsRecycleBin.Instance;
    /// <summary>
    /// Set by the shell to keep a copy of working files just before Git overwrites or removes them: every discard (whole files or
    /// lines) and hard reset calls it with the files' full paths.
    /// </summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task>? BeforeDiscard { get; set; }

    /// <summary>The Branches tab: every local and remote branch and tag, with their actions.</summary>
    public GitBranchesViewModel BranchManager => _branchManager ??= Created(new GitBranchesViewModel(_service, this), manager => manager.Apply(_refs));
    /// <summary>The Compare tab: a branch, tag or commit against the working tree.</summary>
    public GitCompareViewModel Compare => _compare ??= Created(new GitCompareViewModel(_service, this), compare => compare.Apply(_refs));

    // The tabs are made when first shown, after the refresh that read the branches: they start from what it read.
    private static T Created<T>(T model, Action<T> apply)
    {
        apply(model);
        return model;
    }

    /// <summary>How Pull integrates the upstream, remembered per repository.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PullToolTip))]
    public partial GitPullMode PullMode { get; set; }

    public IReadOnlyList<GitChoice<GitPullMode>> PullModes { get; } = [.. new[] { GitPullMode.FastForwardOnly, GitPullMode.Merge, GitPullMode.Rebase }.Select(mode => new GitChoice<GitPullMode>(mode, GitWorkflow.PullModeText(mode)))];

    public string PullToolTip => $"Save documents, then pull ({GitWorkflow.PullModeText(PullMode)}). Requires no uncommitted changes to tracked files.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StashAndRetryCommand))]
    public partial bool CanStashAndRetry { get; set; }

    partial void OnPullModeChanged(GitPullMode value)
    {
        if (_applyingDaily || RepositoryRoot is not { } root) return;
        SavePullModeAsync(root, value).Forget();
    }

    private async Task SavePullModeAsync(string root, GitPullMode mode)
    {
        try
        {
            await _service.SetPullModeAsync(root, mode);
            AppendOutput($"Pull now uses {GitWorkflow.PullModeText(mode)} in this repository.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
    }

    private void ApplyDaily(GitSnapshot snapshot)
    {
        _applyingDaily = true;
        try
        {
            PullMode = snapshot.Daily.PullMode;
        }
        finally
        {
            _applyingDaily = false;
        }
        _refs = snapshot.Daily.Refs;
        ApplyStashes(snapshot.Daily.Stashes);
        _branchManager?.Apply(_refs);
        _compare?.Apply(_refs);
        // The offer stands while there is something to stash.
        if (!snapshot.Changes.Any(change => change.IndexStatus != '?'))
        {
            _stashRetry = null;
            CanStashAndRetry = false;
        }
        ApplyCommitOptions();
    }

    private void NotifyDailyCommands()
    {
        foreach (var command in new IRelayCommand[] { StashAndRetryCommand, FetchAndPruneCommand, PullWithModeCommand })
            command.NotifyCanExecuteChanged();
        NotifyDiscardCommands();
        NotifyCommitCommands();
        NotifyStashCommands();
        _branchManager?.NotifyCommands();
        _compare?.NotifyCommands();
        CommitHistory.NotifyActionCommands();
    }

    // ------------------------------------------------------------------ Sync

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOperate))]
    private Task FetchAndPruneAsync(CancellationToken cancel) =>
        NetworkAsync("Fetch and prune", (signIn, token) => _service.FetchAsync(RepositoryRoot!, prune: true, token, signIn), cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOperate))]
    private Task PullWithModeAsync(CancellationToken cancel)
    {
        var mode = PullMode;
        var label = $"Pull ({GitWorkflow.PullModeText(mode)})";
        return NetworkAsync(label, (signIn, token) => OfferStash(label, t => _service.PullAsync(RepositoryRoot!, mode, t, signIn), save: true, changesWorkspaceFiles: true)(token),
            cancel, save: true, changesWorkspaceFiles: true);
    }

    // ------------------------------------------------------------------ File history and compare

    [RelayCommand(CanExecute = nameof(CanUseChange))]
    private void ShowFileHistory(GitChange? change)
    {
        if (change is not null) CommitHistory.ShowFileHistory(change.Path);
    }

    /// <summary>Opens the Compare tab on one changed file, to choose the branch, tag or commit to compare it with.</summary>
    [RelayCommand(CanExecute = nameof(CanUseChange))]
    private void CompareFile(GitChange? change)
    {
        if (change is null) return;
        Compare.Open(null, change.Path);
        SelectedTab = CompareTab;
    }

    // ------------------------------------------------------------------ Stash and retry

    /// <summary>Wraps an action so a refusal because of local changes offers Stash and retry for it.</summary>
    private Func<CancellationToken, Task<string>> OfferStash(string label, Func<CancellationToken, Task<string>> action, bool save, bool changesWorkspaceFiles) => async token =>
    {
        try
        {
            return await action(token);
        }
        catch (InvalidOperationException exception) when (GitLocalChanges.Is(exception))
        {
            _stashRetry = new(label, action, save, changesWorkspaceFiles);
            CanStashAndRetry = true;
            throw;
        }
    };

    private Task MutateOfferingStashAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool save, bool changesWorkspaceFiles)
    {
        CanStashAndRetry = false;
        return MutateAsync(label, OfferStash(label, action, save, changesWorkspaceFiles), cancel, save, changesWorkspaceFiles);
    }

    private bool CanRetryWithStash() => CanOperate() && CanStashAndRetry && _stashRetry is not null;

    /// <summary>Stashes the uncommitted changes to tracked files, then runs the refused action again. The stash stays for the reader to apply.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRetryWithStash))]
    private Task StashAndRetryAsync(CancellationToken cancel)
    {
        var retry = _stashRetry!;
        _stashRetry = null;
        CanStashAndRetry = false;
        return MutateAsync(retry.Label + " after stashing", async token =>
        {
            var message = "Before " + retry.Label.ToLowerInvariant();
            var stashed = await _service.StashAsync(RepositoryRoot!, message, includeUntracked: false, keepIndex: false, token);
            string output;
            try
            {
                output = await retry.Action(token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw GitFilesChanged.Set(new InvalidOperationException($"{exception.Message}\n\nYour changes were stashed as \"{message}\" before this failed. Apply or pop that stash in Stashes to get them back.", exception));
            }
            return stashed + "\n" + output + "\nYour changes are in the newest stash. Apply or pop it in Stashes to get them back.";
        }, cancel, retry.Save, retry.ChangesWorkspaceFiles);
    }

    // ------------------------------------------------------------------ Confirmation and the before-discard hook

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        if (Dialogs is null)
        {
            Error = "This action needs a confirmation, which cannot be shown here.";
            return false;
        }
        return await Dialogs.ConfirmAsync(title, message);
    }

    private Task BeforeDiscardAsync(IEnumerable<string> relativePaths, CancellationToken cancellationToken)
    {
        if (BeforeDiscard is null || RepositoryRoot is not { } root) return Task.CompletedTask;
        var paths = relativePaths.Select(path => System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return paths.Count == 0 ? Task.CompletedTask : BeforeDiscard(paths, cancellationToken);
    }

    /// <summary>Names a list of items, showing at most <paramref name="limit"/> and how many more.</summary>
    internal static string ListOf(IReadOnlyList<string> items, int limit = 8) =>
        string.Join("\n", items.Take(limit).Select(item => "  • " + item)) + (items.Count > limit ? $"\n  … and {items.Count - limit} more" : "");

    Task IGitOperationHost.MutateAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool changesWorkspaceFiles, bool save) =>
        MutateOfferingStashAsync(label, action, cancel, save, changesWorkspaceFiles);

    Task<bool> IGitOperationHost.ConfirmAsync(string title, string message) => ConfirmAsync(title, message);

    Task IGitOperationHost.BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken) =>
        BeforeDiscard is null || fullPaths.Count == 0 ? Task.CompletedTask : BeforeDiscard(fullPaths, cancellationToken);

    void IGitOperationHost.ShowCompare(string reference, string? path)
    {
        Compare.Open(reference, path);
        SelectedTab = CompareTab;
    }

    IReadOnlyList<GitRefInfo> IGitOperationHost.Refs => _refs;
}
