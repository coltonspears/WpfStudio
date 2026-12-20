using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using WpfStudio.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>What the Worktrees section asks of the shell: the open workspace, opening one, the clipboard and the folder picker.</summary>
public interface IGitWorktreeShell
{
    /// <summary>The solution or project this window has open; null when none is.</summary>
    string? WorkspacePath { get; }
    /// <summary>Opens a workspace in this window, through the shell's own path, which asks about unsaved files first.</summary>
    Task OpenWorktreeHereAsync(string workspacePath);
    /// <summary>Starts another WpfStudio on <paramref name="workspacePath"/>; throws when it cannot start.</summary>
    void OpenWorktreeInNewWindow(string workspacePath);
    /// <summary>False when another application holds the clipboard.</summary>
    bool CopyWorktreeText(string text);
    Task<string?> BrowseWorktreeFolderAsync(string? initialDirectory);
}

/// <summary>One row of the worktree list. The change count is read after the list shows, one worktree at a time, off the UI thread.</summary>
public sealed partial class GitWorktreeRow(GitWorktreeState state) : ObservableObject
{
    public GitWorktreeState State { get; } = state;
    /// <summary>The path as Git printed it, which is what Git is given back.</summary>
    public string Path => State.Info.Path;
    public string Name => State.Info.FolderName;
    /// <summary>The full path written the way this system writes it.</summary>
    public string DisplayPath { get; } = Display(state.Info.Path);
    public string BranchText => State.Info.BranchText;
    public bool IsMain => State.IsMain;
    public bool IsCurrent => State.IsCurrent;
    public bool IsMissing => State.IsMissing;
    public bool IsLocked => State.Info.IsLocked;

    /// <summary>Null until counted; a missing or bare worktree is never counted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChangesText))]
    public partial int? ChangeCount { get; set; }

    public bool CanCount => !IsMissing && !State.Info.IsBare;

    public string ChangesText => !CanCount ? "" : ChangeCount switch
    {
        null => "counting changes…",
        0 => "no changes",
        1 => "1 change",
        var count => $"{count} changes"
    };

    private static string Display(string path)
    {
        try
        {
            return GitWorktreePaths.Normalize(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}

/// <summary>
/// The Worktrees section of the Branches tab: every worktree of the repository, a form for a new one checked as it is filled in, and
/// what can be done with the selected one. Nothing runs until the section is first shown; a list read is cancelled when the repository
/// changes or the section leaves the screen. Every change goes through the Git pane's one busy-guarded action, and the list is read
/// again after each.
/// </summary>
public sealed partial class GitWorktreesViewModel : ObservableObject, IRecipient<GitRepositoryChangedMessage>, IDisposable
{
    private readonly IGitWorktreeService _git;
    private readonly IGitOperationHost _host;
    private readonly IMessenger _messenger;
    private IReadOnlyList<GitWorktreeInfo> _list = [];
    private CancellationTokenSource? _load;
    private Task _loadTask = Task.CompletedTask;
    private bool _active;
    private bool _folderEdited;
    private bool _settingFolder;
    private string? _loadedRoot;
    /// <summary>The error line shows why the list could not be read; a later read that works takes it away, but never an action's failure.</summary>
    private bool _errorFromLoad;

    public GitWorktreesViewModel(IGitWorktreeService git, IGitOperationHost host, IMessenger? messenger = null)
    {
        _git = git;
        _host = host;
        _messenger = messenger ?? host.Messenger;
        // The Git pane's view model announces when a repository opens and when an action starts or ends.
        _messenger.RegisterAll(this);
    }

    public void Dispose() => _messenger.UnregisterAll(this);

    /// <summary>Set by the view from the main window, or by a test. Without it, the actions that need the shell say so.</summary>
    public IGitWorktreeShell? Shell
    {
        get;
        set
        {
            field = value;
            NotifyCommands();
        }
    }

    public ObservableCollection<GitWorktreeRow> Worktrees { get; } = [];

    public ObservableCollection<GitWorktreeBranchChoice> BranchChoices { get; } = [];

    public ObservableCollection<string> StartPoints { get; } = [];

    [ObservableProperty]
    public partial GitWorktreeRow? Selected { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; set; } = "";

    public bool HasError => Error.Length > 0;

    public string Heading => _loadedRoot is null ? "Not read yet" : Worktrees.Count == 1 ? "1 worktree" : $"{Worktrees.Count} worktrees";

    // ------------------------------------------------------------------ New worktree form

    [ObservableProperty]
    public partial bool IsFormOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewBranch))]
    public partial GitWorktreeBranchChoice? SelectedChoice { get; set; }

    /// <summary>The name of the new branch when "New branch…" is chosen.</summary>
    [ObservableProperty]
    public partial string NewBranchName { get; set; } = "";

    /// <summary>Where a new branch starts; defaults to the current branch.</summary>
    [ObservableProperty]
    public partial string? StartPoint { get; set; }

    /// <summary>Follows the branch until the reader types in it; emptying it makes it follow again.</summary>
    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    public partial bool OpenWhenReady { get; set; } = true;

    [ObservableProperty]
    public partial string? BranchProblem { get; private set; }

    [ObservableProperty]
    public partial string? FolderProblem { get; private set; }

    /// <summary>Why Create is disabled, shown beside it; null when it is enabled.</summary>
    [ObservableProperty]
    public partial string? CreateProblem { get; private set; }

    public bool IsNewBranch => SelectedChoice?.Kind == GitWorktreeBranchKind.New;

    /// <summary>A reason for Lock, optional.</summary>
    [ObservableProperty]
    public partial string LockNote { get; set; } = "";

    partial void OnSelectedChoiceChanged(GitWorktreeBranchChoice? value) => FormChanged();
    partial void OnNewBranchNameChanged(string value) => FormChanged();
    partial void OnStartPointChanged(string? value) => Validate();

    partial void OnFolderChanged(string value)
    {
        if (!_settingFolder) _folderEdited = value.Trim().Length > 0;
        if (!_folderEdited && !_settingFolder) SuggestFolder();
        Validate();
    }

    partial void OnSelectedChanged(GitWorktreeRow? value) => NotifyCommands();

    partial void OnIsFormOpenChanged(bool value)
    {
        if (value)
        {
            ResetForm();
        }
        NotifyCommands();
    }

    // ------------------------------------------------------------------ Showing and loading

    /// <summary>The section came on screen: read the list. Called each time, so coming back shows what changed meanwhile.</summary>
    public void Activate()
    {
        _active = true;
        LoadAsync().Forget();
    }

    /// <summary>The section left the screen (the tab changed or the pane closed): stop reading.</summary>
    public void Deactivate()
    {
        _active = false;
        _load?.Cancel();
    }

    /// <summary>Waits for the list read that is running, if any; for tests.</summary>
    public Task WhenLoadedAsync() => _loadTask;

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private Task LoadAsync()
    {
        _load?.Cancel();
        if (_host.RepositoryRoot is not { } root)
        {
            Clear();
            return _loadTask = Task.CompletedTask;
        }
        var load = _load = new CancellationTokenSource();
        return _loadTask = LoadCoreAsync(root, load);
    }

    private async Task LoadCoreAsync(string root, CancellationTokenSource load)
    {
        var token = load.Token;
        IsLoading = true;
        try
        {
            var list = await Task.Run(() => _git.ListWorktreesAsync(root, token), token);
            // Whether each folder exists is a disk read: it stays off the UI thread with the rest.
            var states = await Task.Run(() => GitWorktreeListParser.Describe(list, root, Directory.Exists), token);
            if (token.IsCancellationRequested || root != _host.RepositoryRoot) return;
            var selected = Selected?.Path;
            _list = list;
            _loadedRoot = root;
            if (_errorFromLoad)
            {
                Error = "";
                _errorFromLoad = false;
            }
            GitViewModel.Replace(Worktrees, states.Select(state => new GitWorktreeRow(state)));
            Selected = Worktrees.FirstOrDefault(row => row.Path == selected);
            OnPropertyChanged(nameof(Heading));
            RebuildChoices();
            NotifyCommands();
            foreach (var row in Worktrees.Where(row => row.CanCount).ToList())
            {
                try
                {
                    row.ChangeCount = await Task.Run(() => _git.CountWorktreeChangesAsync(row.Path, token), token);
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException) { /* A worktree Git cannot read shows no count. */ }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            if (!token.IsCancellationRequested)
            {
                Error = GitDiagnosticSanitizer.Redact(exception.Message);
                _errorFromLoad = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_load, load))
            {
                IsLoading = false;
                _load = null;
            }
            load.Dispose();
        }
    }

    private void Clear()
    {
        _list = [];
        _loadedRoot = null;
        Worktrees.Clear();
        Selected = null;
        IsFormOpen = false;
        Error = "";
        OnPropertyChanged(nameof(Heading));
        RebuildChoices();
        NotifyCommands();
    }

    public void Receive(GitRepositoryChangedMessage message)
    {
        if (!ReferenceEquals(message.Source, _host))
        {
            return;
        }
        switch (message.PropertyName)
        {
            case nameof(IGitOperationHost.RepositoryRoot):
                // Another repository: what was read is about the old one.
                _load?.Cancel();
                if (_host.RepositoryRoot != _loadedRoot)
                {
                    Clear();
                }
                if (_active && _host.RepositoryRoot is not null)
                {
                    LoadAsync().Forget();
                }
                break;
            case nameof(IGitOperationHost.Branch):
                RebuildChoices();
                NotifyCommands();
                break;
            case "IsBusy":
                NotifyCommands();
                break;
        }
    }

    // ------------------------------------------------------------------ Form

    private void RebuildChoices()
    {
        var (choice, start) = (SelectedChoice, StartPoint);
        GitViewModel.Replace(BranchChoices, GitWorktreePlan.BranchChoices(_host.Refs, _list));
        GitViewModel.Replace(StartPoints, GitWorktreePlan.StartPoints(_host.Refs));
        SelectedChoice = BranchChoices.FirstOrDefault(c => c == choice) ?? BranchChoices.FirstOrDefault();
        StartPoint = start is not null && StartPoints.Contains(start) ? start : StartPoints.Contains(_host.Branch) ? _host.Branch : StartPoints.FirstOrDefault();
        Validate();
    }

    private void ResetForm()
    {
        NewBranchName = "";
        _folderEdited = false;
        RebuildChoices();
        SuggestFolder();
        Validate();
    }

    private void FormChanged()
    {
        if (!_folderEdited) SuggestFolder();
        Validate();
    }

    private string BranchForFolder => SelectedChoice switch
    {
        null => "",
        { Kind: GitWorktreeBranchKind.New } => NewBranchName.Trim(),
        var choice => choice.LocalName
    };

    private void SuggestFolder()
    {
        if (_host.RepositoryRoot is not { } root) return;
        _settingFolder = true;
        try
        {
            Folder = GitWorktreePlan.SuggestFolder(root, BranchForFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { }
        finally
        {
            _settingFolder = false;
        }
    }

    /// <summary>Checks the form; the folder check reads the disk for that one folder only.</summary>
    private void Validate()
    {
        var root = _host.RepositoryRoot;
        BranchProblem = GitWorktreePlan.BranchProblem(SelectedChoice, NewBranchName, StartPoint, _host.Refs, _list);
        FolderProblem = root is null ? null : GitWorktreePlan.FolderProblem(CleanFolder, root, _list);
        CreateProblem = BusyProblem ?? BranchProblem ?? FolderProblem;
        CreateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The folder as typed, without the quotes File Explorer's "Copy as path" adds.</summary>
    private string CleanFolder => Folder.Trim().Trim('"').Trim();

    // ------------------------------------------------------------------ Why each action is disabled

    private string? BusyProblem => _host.RepositoryRoot is null ? "Open a solution or project in a Git repository first."
        : !_host.CanOperate ? "Wait for the Git action that is running to finish." : _loadedRoot is null ? "The worktree list has not been read yet." : null;

    private string? SelectionProblem => BusyProblem ?? (Selected is null ? "Select a worktree in the list." : null);
    private string? ShellProblem => Shell is null ? "This needs the main window." : null;

    public string? OpenHereProblem => SelectionProblem ?? ShellProblem ?? Selected!.State.OpenHereProblem;
    public string? NewWindowProblem => SelectionProblem ?? ShellProblem ?? Selected!.State.NewWindowProblem;
    public string? CopyPathProblem => (Selected is null ? "Select a worktree in the list." : null) ?? ShellProblem;
    public string? LockProblem => SelectionProblem ?? Selected!.State.LockProblem;
    public string? UnlockProblem => SelectionProblem ?? Selected!.State.UnlockProblem;
    public string? RemoveProblem => SelectionProblem ?? Selected!.State.RemoveProblem;
    public string? PruneProblem => BusyProblem ?? (Worktrees.Any(row => row.IsMissing) ? null : "No worktree is missing its folder.");

    public string OpenHereToolTip => OpenHereProblem ?? "Open the selected worktree's solution in this window. Unsaved files are asked about first.";
    public string NewWindowToolTip => NewWindowProblem ?? "Start another WpfStudio on the selected worktree's solution, so both can be worked on at once.";
    public string CopyPathToolTip => CopyPathProblem ?? "Copy the selected worktree's full path.";
    public string LockToolTip => LockProblem ?? "Lock the selected worktree, so Git never prunes it, for example while it is on a drive that is not connected. The reason is optional.";
    public string UnlockToolTip => UnlockProblem ?? "Unlock the selected worktree.";
    public string RemoveToolTip => RemoveProblem ?? "Delete the selected worktree's folder. Its branch stays. Asks first, and asks again if it has uncommitted changes.";
    public string PruneToolTip => PruneProblem ?? "Show which worktrees Git would forget because their folders are gone, then forget them.";

    private void NotifyCommands()
    {
        CreateProblem = BusyProblem ?? BranchProblem ?? FolderProblem;
        foreach (var command in new IRelayCommand[] { OpenHereCommand, OpenInNewWindowCommand, CopyPathCommand, LockCommand, UnlockCommand, RemoveCommand, PruneMissingCommand, CreateCommand, BrowseFolderCommand })
            command.NotifyCanExecuteChanged();
        foreach (var name in new[] { nameof(OpenHereProblem), nameof(NewWindowProblem), nameof(CopyPathProblem), nameof(LockProblem), nameof(UnlockProblem), nameof(RemoveProblem), nameof(PruneProblem),
                     nameof(OpenHereToolTip), nameof(NewWindowToolTip), nameof(CopyPathToolTip), nameof(LockToolTip), nameof(UnlockToolTip), nameof(RemoveToolTip), nameof(PruneToolTip) })
            OnPropertyChanged(name);
    }

    // ------------------------------------------------------------------ Actions

    private bool CanCreate() => CreateProblem is null && BusyProblem is null;
    private bool CanBrowse() => Shell is not null && _host.RepositoryRoot is not null;
    private bool CanOpenHere() => OpenHereProblem is null;
    private bool CanOpenInNewWindow() => NewWindowProblem is null;
    private bool CanCopyPath() => CopyPathProblem is null;
    private bool CanLock() => LockProblem is null;
    private bool CanUnlock() => UnlockProblem is null;
    private bool CanRemove() => RemoveProblem is null;
    private bool CanPrune() => PruneProblem is null;

    [RelayCommand]
    private void ToggleForm() => IsFormOpen = !IsFormOpen;

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task BrowseFolderAsync()
    {
        var initial = Path.GetDirectoryName(CleanFolder.Length > 0 ? CleanFolder : _host.RepositoryRoot);
        var chosen = await Shell!.BrowseWorktreeFolderAsync(initial is not null && Directory.Exists(initial) ? initial : null);
        if (chosen is not null) Folder = chosen;
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        var (root, choice, folder, name, start, open) = (_host.RepositoryRoot!, SelectedChoice!, GitWorktreePaths.Normalize(CleanFolder), NewBranchName.Trim(), StartPoint, OpenWhenReady);
        var branch = choice.Kind == GitWorktreeBranchKind.New ? name : choice.LocalName;
        var arguments = GitWorktreePlan.AddArguments(choice, folder, name, start);
        if (!await MutateAsync($"Create worktree for {branch}", token => _git.RunWorktreeCommandAsync(root, arguments, token))) return;
        IsFormOpen = false;
        if (open && Worktrees.FirstOrDefault(row => GitWorktreePaths.Same(row.Path, folder)) is { } created)
        {
            Selected = created;
            if (CanOpenInNewWindow()) await OpenInNewWindowAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenHere))]
    private async Task OpenHereAsync()
    {
        if (await WorkspaceOfSelectionAsync() is { } workspace) await Shell!.OpenWorktreeHereAsync(workspace);
    }

    [RelayCommand(CanExecute = nameof(CanOpenInNewWindow))]
    private async Task OpenInNewWindowAsync()
    {
        if (await WorkspaceOfSelectionAsync() is not { } workspace) return;
        try
        {
            Shell!.OpenWorktreeInNewWindow(workspace);
            _host.ReportStatus("Opening " + System.IO.Path.GetFileName(workspace) + " in a new window…");
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            Error = "Another window could not start: " + exception.Message;
        }
    }

    /// <summary>The solution or project to open in the selected worktree, found off the UI thread; null (with the reason shown) when there is none.</summary>
    private async Task<string?> WorkspaceOfSelectionAsync()
    {
        var (row, current, root) = (Selected!, Shell!.WorkspacePath, _host.RepositoryRoot);
        Error = "";
        var workspace = await Task.Run(() => GitWorktreePlan.WorkspaceIn(row.Path, current, root));
        if (workspace is null) Error = $"No solution or project was found in \"{row.Name}\": not at the same place as this window's, nor at its top. Open one from File › Open.";
        return workspace;
    }

    [RelayCommand(CanExecute = nameof(CanCopyPath))]
    private void CopyPath()
    {
        var path = Selected!.DisplayPath;
        if (Shell!.CopyWorktreeText(path)) _host.ReportStatus("Copied " + path);
        else Error = "Another application is holding the clipboard. Try again in a moment.";
    }

    [RelayCommand(CanExecute = nameof(CanLock))]
    private async Task LockAsync()
    {
        var (root, row, note) = (_host.RepositoryRoot!, Selected!, LockNote);
        if (await MutateAsync("Lock worktree " + row.Name, async token =>
            {
                var output = await _git.RunWorktreeCommandAsync(root, GitWorktreeArguments.Lock(row.Path, note), token);
                return output.Length > 0 ? output : $"Locked {row.Name}.";
            }))
            LockNote = "";
    }

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private Task UnlockAsync()
    {
        var (root, row) = (_host.RepositoryRoot!, Selected!);
        return MutateAsync("Unlock worktree " + row.Name, async token =>
        {
            var output = await _git.RunWorktreeCommandAsync(root, GitWorktreeArguments.Unlock(row.Path), token);
            return output.Length > 0 ? output : $"Unlocked {row.Name}.";
        });
    }

    /// <summary>
    /// Deletes the selected worktree's folder after confirming. The changes are counted again at that moment; when there are any, a
    /// second confirmation names how many will be lost, and only then is Git told to force it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync()
    {
        var (root, row) = (_host.RepositoryRoot!, Selected!);
        return MutateAsync("Remove worktree " + row.Name, async token =>
        {
            var changes = await _git.CountWorktreeChangesAsync(row.Path, token);
            var branch = row.State.Info.Branch is { } name ? $"The branch {name} stays in the repository." : "No branch is deleted.";
            var lost = changes == 1 ? "1 uncommitted change" : $"{changes} uncommitted changes";
            if (!await _host.ConfirmAsync("Remove worktree?", $"Remove the worktree \"{row.Name}\" and delete its folder?\n\n{row.DisplayPath}\n\n{branch}" + (changes > 0 ? $"\n\nIt has {lost}." : "")))
                throw new OperationCanceledException();
            if (changes > 0 && !await _host.ConfirmAsync("Lose uncommitted changes?",
                    $"\"{row.Name}\" has {lost}. Removing it deletes them for good: Git keeps no copy and they do not go to the Recycle Bin.\n\nRemove the worktree and lose {(changes == 1 ? "it" : "them")}?"))
                throw new OperationCanceledException();
            var output = await _git.RunWorktreeCommandAsync(root, GitWorktreeArguments.Remove(row.Path, force: changes > 0), token);
            return output.Length > 0 ? output : $"Removed {row.Name}.";
        });
    }

    /// <summary>Shows what <c>git worktree prune --dry-run</c> reports, and prunes only once that is confirmed.</summary>
    [RelayCommand(CanExecute = nameof(CanPrune))]
    private Task PruneMissingAsync()
    {
        var root = _host.RepositoryRoot!;
        return MutateAsync("Prune missing worktrees", async token =>
        {
            var preview = await _git.RunWorktreeCommandAsync(root, GitWorktreeArguments.Prune(dryRun: true), token);
            if (string.IsNullOrWhiteSpace(preview)) return "Git found no missing worktree to prune.";
            if (!await _host.ConfirmAsync("Prune missing worktrees?", $"Git reports:\n\n{preview}\n\nPruning forgets these worktrees. Their branches and commits stay. Prune them?"))
                throw new OperationCanceledException();
            var output = await _git.RunWorktreeCommandAsync(root, GitWorktreeArguments.Prune(dryRun: false), token);
            return output.Length > 0 ? output : "Pruned the missing worktrees.";
        });
    }

    /// <summary>
    /// Runs a change as the Git pane's one action (busy guard, output log, pane refresh), shows a failure here in Git's own words, and
    /// reads the list again whatever happened. True when the change was made.
    /// </summary>
    private async Task<bool> MutateAsync(string label, Func<CancellationToken, Task<string>> action)
    {
        Error = "";
        _errorFromLoad = false;
        var done = false;
        await _host.MutateAsync(label, async token =>
        {
            try
            {
                var output = await action(token);
                done = true;
                return output;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Error = GitDiagnosticSanitizer.Redact(exception.Message);
                throw;
            }
        }, CancellationToken.None, changesWorkspaceFiles: false);
        await LoadAsync();
        return done;
    }
}
