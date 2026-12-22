using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.GitRecover;

/// <summary>
/// Tools > Recover lost work…: the reflog of HEAD or a branch, newest first, with the commits no branch or tag has marked; the
/// dropped stashes Git still keeps, when asked for; the selected commit's files in the commit-diff viewer; and the actions that bring
/// work back. Each action says why it is unavailable instead of failing, asks before it moves anything, and runs as the Git pane's
/// one Git action, which refreshes the pane and the open documents afterwards. Nothing is read until the window opens.
/// </summary>
public sealed partial class GitRecoverViewModel : ObservableObject
{
    /// <summary>The most reflog entries listed; Git keeps 90 days of them, which is rarely more.</summary>
    public const int EntryLimit = 1000;

    private const string BusyProblem = "Wait for the current read or Git action to finish.";
    private const string NoSelectionProblem = "Choose an entry in the list first.";
    private const string StashRefusal = "This is a dropped stash. Apply it, or create a branch at it.";

    private readonly IGitRecoverService _service;
    private readonly IGitRecoverHost _host;
    private GitRecoverLog? _log;
    private IReadOnlyList<GitRecoverStash> _stashes = [];
    private CancellationTokenSource? _load;
    private CancellationTokenSource? _details;
    private CancellationTokenSource? _fileLoad;
    private int _loadVersion;
    private bool _quiet;
    private string _suggestedName = "";

    public GitRecoverViewModel(IGitRecoverService service, IGitRecoverHost host)
    {
        _service = service;
        _host = host;
        ResetMode = ResetModes[1];
        Histories = [HeadHistory];
        SelectedHistory = HeadHistory;
    }

    private static readonly GitChoice<string?> HeadHistory = new(null, "HEAD · everything checked out, committed or reset");

    /// <summary>The three ways to move a branch, each explained in one line.</summary>
    public IReadOnlyList<GitChoice<GitResetMode>> ResetModes { get; } =
    [
        new(GitResetMode.Soft, "Soft · only the branch moves; the difference stays staged"),
        new(GitResetMode.Mixed, "Mixed · the branch moves; the difference stays in your files, unstaged"),
        new(GitResetMode.Hard, "Hard · the branch and your files move; uncommitted changes are discarded"),
    ];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(BusyText))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(BusyText))]
    public partial bool IsSearching { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(BusyText))]
    public partial bool IsActing { get; set; }

    [ObservableProperty]
    public partial bool IsDetailsLoading { get; set; }

    public bool IsBusy => IsLoading || IsSearching || IsActing;
    public string BusyText => IsSearching ? "Looking through every object of the repository for dropped stashes…" : IsActing ? "Running Git…" : IsLoading ? "Reading the reflog…" : "";

    /// <summary>The repository's top folder; null until found.</summary>
    [ObservableProperty]
    public partial string? Root { get; private set; }

    /// <summary>Why there is nothing to list: no workspace, no repository, no commits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; set; } = "";

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>A caveat about the list: it was cut at <see cref="EntryLimit"/>, or the lost marks could not be worked out.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Whose reflog: HEAD first, then each local branch.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GitChoice<string?>> Histories { get; private set; }

    [ObservableProperty]
    public partial GitChoice<string?>? SelectedHistory { get; set; }

    [ObservableProperty]
    public partial bool ShowOnlyLost { get; set; }

    /// <summary>The list shows the dropped stashes Find dropped stashes found instead of the reflog.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHistory))]
    public partial bool ShowsStashes { get; private set; }

    public bool ShowsHistory => !ShowsStashes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows), nameof(EmptyText), nameof(ListCaption))]
    public partial IReadOnlyList<GitRecoverRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial GitRecoverRow? Selected { get; set; }

    public bool HasRows => Rows.Count > 0;
    public bool HasSelection => Selected is not null;

    /// <summary>The selected commit's message and files, and the diff of the chosen file.</summary>
    [ObservableProperty]
    public partial GitCommitDetails? Details { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<GitCommitFile> Files { get; private set; } = [];

    [ObservableProperty]
    public partial GitCommitFile? SelectedFile { get; set; }

    [ObservableProperty]
    public partial GitDiff? Diff { get; private set; }

    [ObservableProperty]
    public partial string NewBranchName { get; set; } = "";

    [ObservableProperty]
    public partial GitChoice<GitResetMode> ResetMode { get; set; }

    /// <summary>The last Git action, when Undo can move the branch back to where it was before it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndo), nameof(UndoLabel), nameof(UndoText))]
    public partial GitRecoverUndo? Undo { get; private set; }

    public bool HasUndo => Undo is not null;
    public string UndoLabel => Undo?.Label ?? "";
    public string UndoText => Undo?.BarText ?? "";

    public string ListCaption
    {
        get
        {
            if (ShowsStashes) return $"DROPPED STASHES · {Rows.Count} · NEWEST FIRST";
            var whose = SelectedHistory?.Value ?? "HEAD";
            var lost = _log?.Entries.Count(entry => entry.IsLost) ?? 0;
            return $"{whose} · NEWEST FIRST" + (lost > 0 ? $" · {lost} NOT ON ANY BRANCH" : "");
        }
    }

    public string EmptyText =>
        HasRows ? ""
        : ShowsStashes ? "No dropped stash was found. Git deletes unreachable commits for good when it cleans up, usually after two weeks."
        : Message is { } message ? message
        : ShowOnlyLost && _log is { Entries.Count: > 0 } ? "Every commit in this history is still on a branch, a remote branch or a tag. Clear “Show only lost commits” to see them all."
        : "";

    // ------------------------------------------------------------------ Why each action is unavailable

    private string? CommonProblem()
    {
        if (IsBusy) return BusyProblem;
        if (Root is null || _log is null) return Message ?? "The repository has not been read yet.";
        return Selected is null ? NoSelectionProblem : null;
    }

    private string? OperationProblem() => _log?.Operation is { } operation ? $"Finish or abort {operation} in the Git pane first." : null;

    public string? CreateBranchProblem => CommonProblem() ?? GitRecoverService.QuickBranchProblem(NewBranchName, _log!.Branches);

    public string? CheckoutProblem => CommonProblem() ?? (Selected!.IsStash ? StashRefusal : null) ?? OperationProblem()
        ?? (!_log!.IsClean ? "Commit or stash your changes first: checking out another commit replaces your working files." : null)
        ?? (Selected.Id == _log.Head && _log.CurrentBranch is null ? "HEAD is already at this commit." : null);

    public string? ResetProblem => CommonProblem() ?? (Selected!.IsStash ? StashRefusal : null) ?? OperationProblem()
        ?? (_log!.CurrentBranch is null ? "HEAD is detached, so there is no branch to move. Create a branch at this entry instead." : null)
        ?? (Selected.Id == _log.Head ? $"{_log.CurrentBranch} already points at this commit." : null);

    public string? CherryPickProblem => CommonProblem() ?? (Selected!.IsStash ? "This is a dropped stash. Apply it to bring its changes back." : null) ?? OperationProblem()
        ?? (!_log!.IsClean ? "Commit or stash your changes first: Git cherry-picks onto a working tree without changes." : null)
        ?? (Selected.Id == _log.Head ? "HEAD is on this commit already, so there is nothing to pick." : null);

    public string? ApplyStashProblem => CommonProblem() ?? (!Selected!.IsStash ? "Only a dropped stash can be applied. Find dropped stashes lists them." : null) ?? OperationProblem();
    public string? CopyProblem => Selected is null ? NoSelectionProblem : null;
    public string? UndoProblem => IsBusy ? BusyProblem : Undo is null ? "There is nothing to undo." : null;

    public string CreateBranchTip => CreateBranchProblem ?? "Create a branch at this commit. A branch keeps it for good; you stay where you are.";
    public string CheckoutTip => CheckoutProblem ?? "Check out this commit with HEAD detached, to look at it or build it. No branch moves.";
    public string ResetTip => ResetProblem ?? $"Move {_log?.CurrentBranch} to this commit, as the dropdown beside it says. Asks first.";
    public string CherryPickTip => CherryPickProblem ?? $"Copy this commit's change onto {_log?.CurrentBranch ?? "HEAD"} as a new commit.";
    public string ApplyStashTip => ApplyStashProblem ?? "Bring this stash's changes back into your working files. The stash itself is not changed.";
    public string CopyTip => CopyProblem ?? "Copy the full commit id.";
    public string UndoTip => UndoProblem ?? Undo!.BarText;

    private static readonly string[] ActionProperties =
    [
        nameof(CreateBranchProblem), nameof(CheckoutProblem), nameof(ResetProblem), nameof(CherryPickProblem), nameof(ApplyStashProblem), nameof(CopyProblem), nameof(UndoProblem),
        nameof(CreateBranchTip), nameof(CheckoutTip), nameof(ResetTip), nameof(CherryPickTip), nameof(ApplyStashTip), nameof(CopyTip), nameof(UndoTip),
    ];

    private void NotifyActions()
    {
        foreach (var name in ActionProperties) OnPropertyChanged(name);
        CreateBranchCommand.NotifyCanExecuteChanged();
        CheckoutCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        CherryPickCommand.NotifyCanExecuteChanged();
        ApplyStashCommand.NotifyCanExecuteChanged();
        CopyShaCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        FindDroppedStashesCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsLoadingChanged(bool value) => NotifyActions();
    partial void OnIsSearchingChanged(bool value) => NotifyActions();
    partial void OnIsActingChanged(bool value) => NotifyActions();
    partial void OnNewBranchNameChanged(string value) => NotifyActions();
    partial void OnUndoChanged(GitRecoverUndo? value) => NotifyActions();

    // ------------------------------------------------------------------ Opening, closing, reading

    /// <summary>Shows the window and reads the repository of the open workspace.</summary>
    public Task OpenAsync()
    {
        if (!IsOpen)
        {
            IsOpen = true;
            _host.OverlayChanged(true);
        }
        Error = "";
        // The workspace may have moved to another repository since the window last read one.
        Root = null;
        return ReloadAsync();
    }

    [RelayCommand]
    private void Close()
    {
        CancelReads();
        if (!IsOpen) return;
        IsOpen = false;
        _host.OverlayChanged(false);
    }

    /// <summary>Another workspace opened: nothing read for the old one is kept.</summary>
    public void WorkspaceChanged()
    {
        CancelReads();
        _log = null;
        _stashes = [];
        Root = null;
        Message = null;
        Notice = null;
        Error = "";
        Status = "";
        Undo = null;
        ShowsStashes = false;
        SetHistories([]);
        RebuildRows();
        NotifyActions();
        if (IsOpen) ReloadAsync().Forget();
    }

    private void CancelReads()
    {
        _loadVersion++;
        _load?.Cancel();
        _details?.Cancel();
        _fileLoad?.Cancel();
        FindDroppedStashesCommand.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => ReloadAsync();

    private bool CanRefresh() => !IsBusy && IsOpen;

    private Task ReloadAsync()
    {
        _load?.Cancel();
        var load = _load = new CancellationTokenSource();
        return LoadCoreAsync(load, ++_loadVersion);
    }

    private async Task LoadCoreAsync(CancellationTokenSource load, int version)
    {
        IsLoading = true;
        try
        {
            if (Root is null)
            {
                var repository = await _service.FindRepositoryAsync(_host.WorkspacePath, load.Token);
                if (version != _loadVersion) return;
                if (repository.Root is null)
                {
                    _log = null;
                    Undo = null;
                    Message = repository.Message;
                    SetHistories([]);
                    RebuildRows();
                    return;
                }
                Root = repository.Root;
            }
            var log = await _service.LoadAsync(Root, SelectedHistory?.Value, EntryLimit, load.Token);
            if (version != _loadVersion) return;
            Apply(log);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or Win32Exception or IOException)
        {
            if (version == _loadVersion) Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_load, load))
            {
                _load = null;
                IsLoading = false;
            }
            load.Dispose();
        }
    }

    private void Apply(GitRecoverLog log)
    {
        _log = log;
        Message = log.Head is null ? "This repository has no commits yet, so there is nothing to recover."
            : log.Entries.Count > 0 ? null
            : log.Branch is null ? "HEAD has no reflog. Git keeps one unless core.logAllRefUpdates is turned off for this repository."
            : $"{log.Branch} has no reflog entries. Git keeps them from when a branch is created, unless core.logAllRefUpdates is turned off.";
        Notice = log.LostProblem ?? (log.HasMore ? $"Showing the newest {EntryLimit:N0} entries; older ones are not listed." : null);
        Undo = log.Undo;
        var wanted = SelectedHistory?.Value;
        SetHistories(log.Branches);
        if (!ShowsStashes) RebuildRows();
        else OnPropertyChanged(nameof(ListCaption));
        NotifyActions();
        // The branch whose history was shown is gone: show HEAD's instead.
        if (wanted is not null && SelectedHistory?.Value is null) ReloadAsync().Forget();
    }

    private void SetHistories(IReadOnlyList<string> branches)
    {
        if (Histories.Skip(1).Select(choice => choice.Value).SequenceEqual(branches, StringComparer.Ordinal)) return;
        var keep = SelectedHistory?.Value;
        _quiet = true;
        try
        {
            Histories = [HeadHistory, .. branches.Select(branch => new GitChoice<string?>(branch, branch))];
            SelectedHistory = Histories.FirstOrDefault(choice => choice.Value == keep) ?? HeadHistory;
        }
        finally
        {
            _quiet = false;
        }
    }

    partial void OnSelectedHistoryChanged(GitChoice<string?>? value)
    {
        if (_quiet) return;
        ShowsStashes = false;
        if (IsOpen) ReloadAsync().Forget();
    }

    partial void OnShowOnlyLostChanged(bool value) => RebuildRows();
    partial void OnShowsStashesChanged(bool value) => RebuildRows();

    /// <summary>Builds the list from what was read, keeping the selected entry when it is still there.</summary>
    private void RebuildRows()
    {
        var keep = Selected;
        IReadOnlyList<GitRecoverRow> rows = ShowsStashes
            ? [.. _stashes.Select(stash => new GitRecoverRow(stash))]
            : [.. (_log?.Entries ?? []).Where(entry => !ShowOnlyLost || entry.IsLost).Select(entry => new GitRecoverRow(entry))];
        _quiet = true;
        try
        {
            Rows = rows;
            Selected = keep is null ? null : rows.FirstOrDefault(row => row.Id == keep.Id && row.Selector == keep.Selector) ?? rows.FirstOrDefault(row => row.Id == keep.Id);
        }
        finally
        {
            _quiet = false;
        }
        OnPropertyChanged(nameof(EmptyText));
        SelectionChanged();
    }

    partial void OnSelectedChanged(GitRecoverRow? value)
    {
        if (!_quiet) SelectionChanged();
    }

    private void SelectionChanged()
    {
        var row = Selected;
        // Suggest a branch name until one is typed.
        if (NewBranchName.Length == 0 || NewBranchName == _suggestedName)
        {
            _suggestedName = row is null ? "" : "recovered-" + row.ShortId;
            NewBranchName = _suggestedName;
        }
        LoadDetailsAsync(row).Forget();
        NotifyActions();
    }

    // ------------------------------------------------------------------ The selected commit's files

    private Task LoadDetailsAsync(GitRecoverRow? row)
    {
        // A read for another row still running would overwrite what this row shows.
        _details?.Cancel();
        _details = null;
        IsDetailsLoading = false;
        if (row is not null && Details?.Id == row.Id) return Task.CompletedTask;
        _fileLoad?.Cancel();
        if (row is null || Root is not { } root)
        {
            Details = null;
            SetFiles([]);
            Diff = null;
            return Task.CompletedTask;
        }
        var load = _details = new CancellationTokenSource();
        return LoadDetailsCoreAsync(root, row.Id, load);
    }

    private async Task LoadDetailsCoreAsync(string root, string id, CancellationTokenSource load)
    {
        IsDetailsLoading = true;
        try
        {
            var details = await _host.LoadCommitAsync(root, id, load.Token);
            if (load.IsCancellationRequested) return;
            Details = details;
            SetFiles(details.Files);
            await LoadFileAsync(SelectedFile);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            if (load.IsCancellationRequested) return;
            Details = null;
            SetFiles([]);
            Diff = new("", "", "", Message: GitDiagnosticSanitizer.Redact(exception.Message));
        }
        finally
        {
            if (ReferenceEquals(_details, load))
            {
                _details = null;
                IsDetailsLoading = false;
            }
            load.Dispose();
        }
    }

    private void SetFiles(IReadOnlyList<GitCommitFile> files)
    {
        _quiet = true;
        try
        {
            Files = files;
            SelectedFile = files.FirstOrDefault();
        }
        finally
        {
            _quiet = false;
        }
        if (files.Count == 0) Diff = null;
    }

    partial void OnSelectedFileChanged(GitCommitFile? value)
    {
        if (!_quiet) LoadFileAsync(value).Forget();
    }

    private Task LoadFileAsync(GitCommitFile? file)
    {
        _fileLoad?.Cancel();
        _fileLoad = null;
        if (file is null || Details is not { } details || Root is not { } root)
        {
            Diff = null;
            return Task.CompletedTask;
        }
        var load = _fileLoad = new CancellationTokenSource();
        return LoadFileCoreAsync(root, details, file, load);
    }

    private async Task LoadFileCoreAsync(string root, GitCommitDetails details, GitCommitFile file, CancellationTokenSource load)
    {
        try
        {
            var diff = await _host.LoadCommitFileDiffAsync(root, details, file, load.Token);
            if (!load.IsCancellationRequested) Diff = diff;
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            if (!load.IsCancellationRequested) Diff = new(file.Path, Path.Combine(root, file.Path), "", Message: GitDiagnosticSanitizer.Redact(exception.Message));
        }
        finally
        {
            if (ReferenceEquals(_fileLoad, load)) _fileLoad = null;
            load.Dispose();
        }
    }

    // ------------------------------------------------------------------ Dropped stashes

    /// <summary>Lists the stash commits no stash holds any more. Reads every object of the repository, so it runs only when asked; Cancel stops it.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFindDroppedStashes))]
    private async Task FindDroppedStashesAsync(CancellationToken cancel)
    {
        if (Root is not { } root) return;
        IsSearching = true;
        Error = "";
        Status = "";
        try
        {
            var stashes = await _service.FindDroppedStashesAsync(root, cancel);
            if (!string.Equals(Root, root, StringComparison.Ordinal)) return;
            _stashes = stashes;
            if (ShowsStashes) RebuildRows();
            else ShowsStashes = true;
            Status = stashes.Count switch
            {
                0 => "No dropped stash was found.",
                1 => "Found 1 dropped stash.",
                var count => $"Found {count} dropped stashes.",
            };
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status = "Stopped looking for dropped stashes.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
        finally
        {
            IsSearching = false;
        }
    }

    private bool CanFindDroppedStashes() => Root is not null && !IsBusy;

    /// <summary>Back from the dropped stashes to the reflog.</summary>
    [RelayCommand]
    private void ShowHistory() => ShowsStashes = false;

    // ------------------------------------------------------------------ Actions

    [RelayCommand(CanExecute = nameof(CanCreateBranch))]
    private Task CreateBranchAsync() => RunAsync(async () =>
    {
        var (root, row, name) = (Root!, Selected!, NewBranchName.Trim());
        if (await ActAsync($"Create branch {name} at {row.ShortId}", token => _service.CreateBranchAsync(root, name, row.Id, token), changesWorkspaceFiles: false, saveFirst: false)
            is { Kind: GitRecoverOutcomeKind.Done })
        {
            _suggestedName = "";
            NewBranchName = "";
        }
    });

    private bool CanCreateBranch() => CreateBranchProblem is null;

    [RelayCommand(CanExecute = nameof(CanCheckout))]
    private Task CheckoutAsync() => RunAsync(async () =>
    {
        var (root, row) = (Root!, Selected!);
        var leaving = _log?.CurrentBranch is { } branch ? $"You leave {branch}, which stays where it is." : "No branch moves.";
        if (!await _host.ConfirmAsync($"Check out {row.ShortId}",
                $"Check out {row.ShortId} “{row.Subject}” with HEAD detached?\n\nYour working files change to match it. {leaving} Commits you make there belong to no branch until you create one, so create a branch first if you mean to keep working on it."))
        {
            Status = "Nothing was checked out.";
            return;
        }
        await ActAsync($"Check out {row.ShortId}", token => _service.CheckoutAsync(root, row.Id, token), changesWorkspaceFiles: true, saveFirst: true);
    });

    private bool CanCheckout() => CheckoutProblem is null;

    /// <summary>
    /// Moves the current branch to the selected commit after naming the commits that leave it. A hard reset saves the open documents
    /// first, refuses to write over files Git does not track, always asks a second time naming the uncommitted changes it discards,
    /// and lets the shell keep a copy of them before Git does.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReset))]
    private Task ResetAsync() => RunAsync(async () =>
    {
        var (root, row, mode, branch) = (Root!, Selected!, ResetMode.Value, _log!.CurrentBranch!);
        var name = mode.ToString().ToLowerInvariant();
        var hard = mode == GitResetMode.Hard;
        if (hard && !await _host.SaveOpenDocumentsAsync(CancellationToken.None))
        {
            Error = "Save or close the open documents first, so the reset does not write over unsaved work.";
            return;
        }
        var impact = await _service.GetResetImpactAsync(root, row.Id, hard, CancellationToken.None);
        if (hard && impact.Overwritten.Count > 0)
        {
            Error = $"A hard reset to {row.ShortId} would write over {Count(impact.Overwritten.Count, "file")} Git does not track (untracked or ignored):\n{GitViewModel.ListOf(impact.Overwritten)}\nMove or rename them first.";
            return;
        }
        var leaving = impact.Leaving.Count == 0 ? $"No commit leaves {branch}."
            : $"{impact.Leaving.Count}{(impact.Leaving.Count >= 50 ? "+" : "")} commit{(impact.Leaving.Count == 1 ? "" : "s")} leave {branch}. They stay in this list:\n{GitViewModel.ListOf(impact.Leaving)}";
        var files = mode switch
        {
            GitResetMode.Soft => "Your working files do not change; the difference between the two commits is staged.",
            GitResetMode.Mixed => "Your working files do not change; the difference between the two commits stays in them, unstaged.",
            _ => $"Your working files change to match {row.ShortId}.",
        };
        var pushed = impact.PushedTo is null ? "" : $"\n\n{impact.PushedTo} has the commit {branch} is on now. Pushing {branch} afterwards needs a force push, which rewrites it for everyone.";
        if (!await _host.ConfirmAsync($"Reset {branch} ({name})", $"Move {branch} from {Short(impact.Head)} to {row.ShortId} “{row.Subject}”?\n\n{leaving}\n\n{files}{pushed}"))
        {
            Status = "Nothing was reset.";
            return;
        }
        if (hard)
        {
            var lost = impact.ChangedFiles.Count == 0
                ? "No tracked file has uncommitted changes, so none are discarded."
                : $"It discards the uncommitted changes in {Count(impact.ChangedFiles.Count, "file")}, including edits in open documents, which were just saved:\n{GitViewModel.ListOf(impact.ChangedFiles)}\n\nGit cannot bring these back.";
            if (!await _host.ConfirmAsync("Discard uncommitted changes", $"A hard reset of {branch} to {row.ShortId} replaces your working files. {lost} Untracked and ignored files are kept.\n\nReset hard anyway?"))
            {
                Status = "Nothing was reset.";
                return;
            }
        }
        await ActAsync($"Reset {branch} ({name}) to {row.ShortId}", async token =>
        {
            if (hard) await _host.BeforeDiscardAsync([.. impact.ChangedFiles.Select(path => Path.GetFullPath(Path.Combine(root, path)))], token);
            return await _service.ResetAsync(root, mode, row.Id, impact.Head, token);
        }, changesWorkspaceFiles: mode != GitResetMode.Soft, saveFirst: false);
    });

    private bool CanReset() => ResetProblem is null;

    [RelayCommand(CanExecute = nameof(CanCherryPick))]
    private Task CherryPickAsync() => RunAsync(async () =>
    {
        var (root, row) = (Root!, Selected!);
        await ActAsync($"Cherry-pick {row.ShortId}", token => _service.CherryPickAsync(root, row.Id, row.ParentCount, token), changesWorkspaceFiles: true, saveFirst: true, showConflicts: true);
    });

    private bool CanCherryPick() => CherryPickProblem is null;

    [RelayCommand(CanExecute = nameof(CanApplyStash))]
    private Task ApplyStashAsync() => RunAsync(async () =>
    {
        var (root, row) = (Root!, Selected!);
        await ActAsync($"Apply dropped stash {row.ShortId}", token => _service.ApplyStashAsync(root, row.Id, token), changesWorkspaceFiles: true, saveFirst: true, showConflicts: true);
    });

    private bool CanApplyStash() => ApplyStashProblem is null;

    [RelayCommand(CanExecute = nameof(CanCopySha))]
    private void CopySha()
    {
        if (Selected is not { } row) return;
        if (_host.CopyText(row.Id))
        {
            Error = "";
            Status = $"Copied {row.Id}.";
        }
        else Error = "The clipboard is in use by another program. Try again.";
    }

    private bool CanCopySha() => CopyProblem is null;

    /// <summary>Moves the branch back to where it was before the last reset, amend, merge, pull or rebase, after saying exactly what moves where.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => RunAsync(async () =>
    {
        if (Undo is not { } undo || Root is not { } root) return;
        if (!await _host.ConfirmAsync(undo.Label, undo.ConfirmText))
        {
            Status = "Nothing was undone.";
            return;
        }
        var amend = undo.Action == GitRecoverAction.Amend;
        await ActAsync(undo.Label, token => _service.UndoAsync(root, undo, token), changesWorkspaceFiles: !amend, saveFirst: !amend);
    });

    private bool CanUndo() => UndoProblem is null;

    /// <summary>Runs an action's own steps (reads, confirmations) with the window busy, showing a failure instead of throwing.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        IsActing = true;
        Error = "";
        Status = "";
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled. Nothing was changed.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or Win32Exception or IOException)
        {
            Error = GitDiagnosticSanitizer.Redact(exception.Message);
        }
        finally
        {
            IsActing = false;
        }
    }

    /// <summary>Runs the Git part of an action as the Git pane's Git action, says how it ended, and reads the list again.</summary>
    private async Task<GitRecoverOutcome> ActAsync(string label, Func<CancellationToken, Task<string>> action, bool changesWorkspaceFiles, bool saveFirst, bool showConflicts = false)
    {
        var outcome = await _host.RunGitActionAsync(label, action, changesWorkspaceFiles, saveFirst, CancellationToken.None);
        switch (outcome.Kind)
        {
            case GitRecoverOutcomeKind.Done:
                Status = outcome.Message.Length > 0 ? outcome.Message : label + " finished.";
                break;
            case GitRecoverOutcomeKind.Cancelled:
                Status = "Cancelled. Refresh to see the repository as it is now.";
                break;
            case GitRecoverOutcomeKind.Busy:
                Error = "Another Git action is running. Try again when it finishes.";
                break;
            default:
                Error = outcome.Message.Length > 0 ? outcome.Message : label + " failed.";
                break;
        }
        if (outcome.Kind == GitRecoverOutcomeKind.Busy) return outcome;
        await ReloadAsync();
        if (showConflicts && outcome.Kind == GitRecoverOutcomeKind.Done && (_log?.Operation is not null || outcome.Message.Contains("Git pane", StringComparison.Ordinal))) _host.ShowGitPane();
        return outcome;
    }

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
    private static string Short(string id) => id[..Math.Min(7, id.Length)];
}
