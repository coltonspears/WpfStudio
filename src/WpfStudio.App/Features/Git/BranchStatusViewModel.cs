using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Session;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Core.Session;

namespace WpfStudio.App.Features.Git;

/// <summary>What the status bar's branch section asks of the shell, beside opening worktrees.</summary>
public interface IBranchStatusHost : IGitWorktreeShell
{
    IUiDispatcher Dispatcher { get; }
    CancellationToken Lifetime { get; }
    /// <summary>Reads the workspace's repository into the Git pane's view model, for the first time or again.</summary>
    Task LoadGitAsync();
    /// <summary>Brings the Git pane forward on one of its tabs.</summary>
    Task ShowGitTabAsync(int tab);
    void ReportBackgroundFault(Exception fault);
}

public enum BranchStatusSection
{
    Branches,
    Stashes,
    Worktrees
}

/// <summary>
/// The branch in the status bar and the popup behind it: switch to a branch, create one, put changes aside in a stash and bring them
/// back, and open or add a worktree. The label costs one small file read each time Git's HEAD changes; the repository is read only when
/// the popup opens. Every change runs as the Git pane's one action, so the two never overlap and both show the result.
/// </summary>
public sealed partial class BranchStatusViewModel : ObservableObject, IDisposable
{
    /// <summary>Git writes several files for one checkout; the label is read once they have settled.</summary>
    internal static TimeSpan SettleDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    private readonly GitService _service;
    private readonly IBranchStatusHost _host;
    private IReadOnlyList<GitWorktreeInfo> _worktrees = [];
    private SessionHeadWatcher? _watcher;
    private CancellationTokenSource? _read;
    private CancellationTokenSource? _load;
    private Func<CancellationToken, Task<string>>? _refused;
    private string? _workspacePath;
    private string? _headFile;
    private string _refusedLabel = "";

    public BranchStatusViewModel(GitViewModel git, GitService service, IBranchStatusHost host)
    {
        Git = git;
        _service = service;
        _host = host;
        git.PropertyChanged += GitChanged;
        git.RepositoryChanged += HeadMayHaveChanged;
        foreach (var command in RemoteCommands) command.CanExecuteChanged += RemoteCommandsChanged;
    }

    private IEnumerable<IAsyncRelayCommand> RemoteCommands => [Git.FetchCommand, Git.PullWithModeCommand, Git.PushCommand];

    /// <summary>The Git pane's view model: its counts, stashes, errors and busy state show here too.</summary>
    public GitViewModel Git { get; }

    /// <summary>The branch, or "detached at 1a2b3c4"; null when the workspace is not in a Git repository.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBranch))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial string? Branch { get; private set; }

    /// <summary>The linked worktree this window works in; null in the main one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial string? WorktreeName { get; private set; }

    /// <summary>
    /// The folder of the repository that the workspace is in, known before the repository itself is read; null outside one.
    /// </summary>
    [ObservableProperty]
    public partial string? RepositoryRoot { get; private set; }

    public bool HasBranch => Branch is not null;
    public string ToolTip => Branch is null
        ? ""
        : (WorktreeName is null ? $"On {Branch}." : $"On {Branch}, in the worktree {WorktreeName}.") + " Switch or create a branch, stash changes, or open a worktree.";

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBranches))]
    [NotifyPropertyChangedFor(nameof(IsStashes))]
    [NotifyPropertyChangedFor(nameof(IsWorktrees))]
    public partial BranchStatusSection Section { get; set; }

    public bool IsBranches
    {
        get => Section == BranchStatusSection.Branches;
        set => Choose(value, BranchStatusSection.Branches);
    }

    public bool IsStashes
    {
        get => Section == BranchStatusSection.Stashes;
        set => Choose(value, BranchStatusSection.Stashes);
    }

    public bool IsWorktrees
    {
        get => Section == BranchStatusSection.Worktrees;
        set => Choose(value, BranchStatusSection.Worktrees);
    }

    /// <summary>Both the filter of the list and the name of a branch to create, so a branch that is not there is one click away.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewName))]
    [NotifyPropertyChangedFor(nameof(OffersNewBranch))]
    [NotifyPropertyChangedFor(nameof(NewNameProblem))]
    [NotifyCanExecuteChangedFor(nameof(CreateBranchCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateInWorktreeCommand))]
    public partial string Text { get; set; } = "";

    /// <summary>Where a new branch starts; the current branch until another is chosen.</summary>
    [ObservableProperty]
    public partial string? StartPoint { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the last action did not work, in Git's own words where it has any.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    /// <summary>The switch was refused because of uncommitted changes, which can be stashed or carried along.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CarryChangesCommand))]
    [NotifyCanExecuteChangedFor(nameof(StashAndContinueCommand))]
    public partial bool IsBlockedByChanges { get; private set; }

    public ObservableCollection<GitBranchRow> Branches { get; } = [];
    public ObservableCollection<GitWorktreeRow> Worktrees { get; } = [];
    public ObservableCollection<string> StartPoints { get; } = [];

    public bool HasError => Error.Length > 0;
    public string NewName => Text.Trim();
    public bool OffersNewBranch => NewName.Length > 0 && Git.HasRepository && !Refs.Any(r => (r.IsLocal && r.Name == NewName) || (r.IsRemote && r.Name == NewName));
    public string? NewNameProblem => OffersNewBranch ? GitBranchNames.Problem(NewName, Refs.Where(r => r.IsLocal).Select(r => r.Name)) : null;
    public bool HasNoBranches => Branches.Count == 0 && !IsLoading && !OffersNewBranch;
    public string StashesLabel => Git.Stashes.Count == 0 ? "Stashes" : $"Stashes ({Git.Stashes.Count})";
    public string WorktreesLabel => Worktrees.Count == 0 ? "Worktrees" : $"Worktrees ({Worktrees.Count})";

    /// <summary>One line on where the branch stands: "3 changed files · ahead 2 of origin/main".</summary>
    public string Summary => !Git.HasRepository
        ? IsLoading ? "Reading the repository…" : Git.Status
        : (Git.ChangeCount switch
        {
            0 => "No uncommitted changes",
            1 => "1 uncommitted change",
            var count => $"{count} uncommitted changes"
        }) + (Git.Tracking.Length > 0 ? " · " + Git.Tracking : "");

    private IGitOperationHost Operations => Git;
    private IReadOnlyList<GitRefInfo> Refs => Operations.Refs;
    private bool CanAct => !IsLoading && Operations.CanOperate;

    // ------------------------------------------------------------------ The label

    /// <summary>The shell opened or closed a workspace: follow its repository's HEAD.</summary>
    public void WorkspaceChanged(string? workspacePath)
    {
        // The shell swaps the workspace's model as its projects change; the repository is still the same then.
        if (string.Equals(workspacePath, _workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        _workspacePath = workspacePath;
        IsOpen = false;
        _load?.Cancel();
        IsLoading = false;
        _watcher?.Dispose();
        _watcher = null;
        _headFile = null;
        RepositoryRoot = null;
        _worktrees = [];
        Worktrees.Clear();
        Branches.Clear();
        StartPoints.Clear();
        StartPoint = null;
        ClearRefusal();
        Section = BranchStatusSection.Branches;
        var token = Restart(ref _read);
        if (workspacePath is null)
        {
            Branch = null;
            WorktreeName = null;
            return;
        }
        FollowAsync(workspacePath, token).Forget(_host.ReportBackgroundFault);
    }

    private async Task FollowAsync(string workspacePath, CancellationToken token)
    {
        var headFile = await Task.Run(() => SessionGitHead.FindHeadFile(workspacePath), CancellationToken.None);
        var branch = headFile is null ? null : await Task.Run(() => SessionGitHead.Describe(headFile), CancellationToken.None);
        var worktree = headFile is null ? null : await Task.Run(() => SessionGitHead.WorktreeName(headFile), CancellationToken.None);
        var root = await Task.Run(() => SessionGitHead.FindRoot(workspacePath), CancellationToken.None);
        if (token.IsCancellationRequested) return;
        _headFile = headFile;
        RepositoryRoot = root;
        Branch = branch;
        WorktreeName = worktree;
        if (headFile is not null) _watcher = SessionHeadWatcher.Watch(headFile, HeadMayHaveChanged);
    }

    /// <summary>Git's HEAD may have changed, from here, a terminal or another program. Safe on any thread.</summary>
    private void HeadMayHaveChanged() => _host.Dispatcher.Post(() =>
    {
        if (_headFile is { } headFile) ReadLaterAsync(headFile, Restart(ref _read)).Forget(_host.ReportBackgroundFault);
    });

    private async Task ReadLaterAsync(string headFile, CancellationToken token)
    {
        await Task.Delay(SettleDelay, CancellationToken.None);
        if (token.IsCancellationRequested) return;
        var branch = await Task.Run(() => SessionGitHead.Describe(headFile), CancellationToken.None);
        // A HEAD caught while Git replaces it says nothing; the write that follows is reported as well.
        if (!token.IsCancellationRequested && branch is not null) Branch = branch;
    }

    private CancellationToken Restart(ref CancellationTokenSource? source)
    {
        source?.Cancel();
        source = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        return source.Token;
    }

    // ------------------------------------------------------------------ The popup

    /// <summary>Opens the popup on a section, from the palette or a menu.</summary>
    public void Show(BranchStatusSection section)
    {
        Section = section;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    partial void OnIsOpenChanged(bool value)
    {
        if (!value) return;
        Text = "";
        // The current branch may be another one by now; reading the repository fills it in.
        StartPoint = null;
        ClearRefusal();
        LoadAsync().Forget(_host.ReportBackgroundFault);
    }

    partial void OnTextChanged(string value) => ShowBranches();

    partial void OnIsLoadingChanged(bool value) => NotifyState();

    partial void OnSectionChanged(BranchStatusSection value) => CountWorktreeChangesAsync().Forget(_host.ReportBackgroundFault);

    private void Choose(bool chosen, BranchStatusSection section)
    {
        if (chosen) Section = section;
    }

    /// <summary>Reads the repository again: branches, stashes and how far the branch is ahead come with the Git pane's own refresh.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        var token = Restart(ref _load);
        IsLoading = true;
        try
        {
            await _host.LoadGitAsync();
            if (token.IsCancellationRequested) return;
            await ReadWorktreesAsync(token);
        }
        finally
        {
            if (!token.IsCancellationRequested) IsLoading = false;
        }
        await CountWorktreeChangesAsync();
    }

    private async Task ReadWorktreesAsync(CancellationToken token)
    {
        IReadOnlyList<GitWorktreeState> states = [];
        IReadOnlyList<GitWorktreeInfo> list = [];
        if (Git.RepositoryRoot is { } root)
        {
            try
            {
                list = await Task.Run(() => _service.ListWorktreesAsync(root, token), token);
                states = await Task.Run(() => GitWorktreeListParser.Describe(list, root, Directory.Exists), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
            {
                Error = GitDiagnosticSanitizer.Redact(exception.Message);
            }
        }
        if (token.IsCancellationRequested) return;
        _worktrees = list;
        GitViewModel.Replace(Worktrees, states.Select(state => new GitWorktreeRow(state)));
        OnPropertyChanged(nameof(WorktreesLabel));
        ShowRepository();
    }

    /// <summary>Counting runs Git in every worktree, so it waits until their list is looked at.</summary>
    private async Task CountWorktreeChangesAsync()
    {
        if (!IsOpen || !IsWorktrees || IsLoading || _load is not { } load) return;
        var token = load.Token;
        foreach (var row in Worktrees.Where(row => row.CanCount && row.ChangeCount is null).ToList())
        {
            try
            {
                row.ChangeCount = await Task.Run(() => _service.CountWorktreeChangesAsync(row.Path, token), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
            {
                // A worktree Git cannot read shows no count.
            }
        }
    }

    private void GitChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(GitViewModel.IsBusy) or nameof(GitViewModel.RepositoryRoot) or nameof(GitViewModel.Tracking) or nameof(GitViewModel.ChangeCount))
        {
            // The refresh that ends an action replaces the branches and the stashes.
            if (args.PropertyName == nameof(GitViewModel.IsBusy) && !Git.IsBusy && IsOpen)
            {
                ShowRepository();
                // The popup opened while the Git pane was still loading the repository, so there was nothing to read worktrees from.
                if (_worktrees.Count == 0 && !IsLoading && Git.RepositoryRoot is not null) LoadAsync().Forget(_host.ReportBackgroundFault);
            }
            NotifyState();
        }
        else if (args.PropertyName == nameof(GitViewModel.StashesHeading)) OnPropertyChanged(nameof(StashesLabel));
    }

    private void ShowRepository()
    {
        var start = StartPoint;
        GitViewModel.Replace(StartPoints, GitWorktreePlan.StartPoints(Refs));
        StartPoint = start is not null && StartPoints.Contains(start) ? start : StartPoints.Contains(Git.Branch) ? Git.Branch : null;
        ShowBranches();
        OnPropertyChanged(nameof(OffersNewBranch));
        OnPropertyChanged(nameof(NewNameProblem));
        NotifyState();
    }

    private void ShowBranches()
    {
        GitViewModel.Replace(Branches, GitBranchRow.List(Refs, _worktrees, NewName));
        OnPropertyChanged(nameof(HasNoBranches));
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasNoBranches));
        foreach (var command in new IRelayCommand[]
                 {
                     UseBranchCommand, CreateBranchCommand, CreateInWorktreeCommand, AddWorktreeCommand, CarryChangesCommand, StashAndContinueCommand,
                     StashChangesCommand, ApplyStashCommand, PopStashCommand, DropStashCommand, OpenWorktreeCommand, OpenWorktreeInNewWindowCommand
                 })
            command.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ Branches

    private bool CanUseBranch(GitBranchRow? row) => CanAct && row is { IsCurrent: false };

    /// <summary>Switches to a local branch, checks out a remote one, or opens the worktree that has it.</summary>
    [RelayCommand(CanExecute = nameof(CanUseBranch))]
    private Task UseBranchAsync(GitBranchRow? row)
    {
        if (row is null) return Task.CompletedTask;
        if (row.IsElsewhere) return OpenAsync(row.Worktree!.Path, newWindow: false);
        var root = Git.RepositoryRoot!;
        return row.IsRemote
            ? ChangeAsync("Check out " + row.Name, token => _service.CheckoutTrackingAsync(root, row.Name, row.Ref.RemoteBranch, token))
            : ChangeAsync("Switch to " + row.Name, token => _service.SwitchBranchAsync(root, row.Name, cancellationToken: token));
    }

    private bool CanCreateBranch() => CanAct && OffersNewBranch && NewNameProblem is null;

    /// <summary>
    /// Creates the typed branch and switches to it. Uncommitted changes come along, as they do with <c>git switch -c</c>; from another
    /// start point Git refuses, keeping the files, when one of them would be overwritten.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCreateBranch))]
    private Task CreateBranchAsync()
    {
        var (root, name, start) = (Git.RepositoryRoot!, NewName, StartPoint);
        // Before the first commit there is nothing to start from, and Git makes the branch when that commit is made.
        return ChangeAsync("Create branch " + name, token => Refs.Count == 0
            ? _service.SwitchBranchAsync(root, name, create: true, token)
            : _service.CreateBranchAsync(root, name, start ?? "HEAD", switchTo: true, token),
            // A branch at the current commit leaves every file as it is, so nothing has to be loaded again.
            changesFiles: start is not null && start != Git.Branch);
    }

    private bool CanFetch() => Git.FetchCommand.CanExecute(null);
    private bool CanPull() => Git.PullWithModeCommand.CanExecute(null);
    private bool CanPush() => Git.PushCommand.CanExecute(null);

    [RelayCommand(CanExecute = nameof(CanFetch))]
    private Task FetchAsync() => RunGitAsync(Git.FetchCommand);

    [RelayCommand(CanExecute = nameof(CanPull))]
    private Task PullAsync() => RunGitAsync(Git.PullWithModeCommand);

    [RelayCommand(CanExecute = nameof(CanPush))]
    private Task PushAsync() => RunGitAsync(Git.PushCommand);

    private void RemoteCommandsChanged(object? sender, EventArgs args)
    {
        FetchCommand.NotifyCanExecuteChanged();
        PullCommand.NotifyCanExecuteChanged();
        PushCommand.NotifyCanExecuteChanged();
    }

    private bool CanContinue() => CanAct && IsBlockedByChanges && _refused is not null;

    /// <summary>Goes on with the refused switch and applies the uncommitted changes on the other branch.</summary>
    [RelayCommand(CanExecute = nameof(CanContinue))]
    private Task CarryChangesAsync()
    {
        var (root, label, action) = (Git.RepositoryRoot!, _refusedLabel, _refused!);
        return ChangeAsync(label + " with your changes", token => _service.CarryChangesAsync(root, StashNote(label), action, token));
    }

    /// <summary>Goes on with the refused switch and leaves the uncommitted changes in a stash.</summary>
    [RelayCommand(CanExecute = nameof(CanContinue))]
    private Task StashAndContinueAsync()
    {
        var (root, label, action) = (Git.RepositoryRoot!, _refusedLabel, _refused!);
        return ChangeAsync(label + " after stashing", async token =>
        {
            var stashed = await _service.StashAsync(root, StashNote(label), includeUntracked: false, keepIndex: false, token);
            try
            {
                // Cancelling here would leave the files in the stash without a word.
                return stashed + "\n" + await action(CancellationToken.None);
            }
            catch (Exception exception)
            {
                throw GitFilesChanged.Set(new InvalidOperationException($"{exception.Message}\n\nYour changes were stashed as \"{StashNote(label)}\" before this failed. Pop that stash to get them back.", exception));
            }
        });
    }

    private string StashNote(string label) => $"From {Branch}, before: {label}";

    // ------------------------------------------------------------------ Stashes

    private bool CanUseStash(GitStash? stash) => CanAct && stash is not null;

    [RelayCommand(CanExecute = nameof(CanUseStash))]
    private Task ApplyStashAsync(GitStash? stash) => RunStashAsync(stash, Git.ApplyStashCommand);

    [RelayCommand(CanExecute = nameof(CanUseStash))]
    private Task PopStashAsync(GitStash? stash) => RunStashAsync(stash, Git.PopStashCommand);

    [RelayCommand(CanExecute = nameof(CanUseStash))]
    private Task DropStashAsync(GitStash? stash) => RunStashAsync(stash, Git.DropStashCommand);

    private Task RunStashAsync(GitStash? stash, IAsyncRelayCommand command)
    {
        Git.SelectedStash = stash;
        return RunGitAsync(command);
    }

    private bool CanStashChanges() => CanAct && Git.StashChangesCommand.CanExecute(null);

    /// <summary>All the changes, whatever the Git pane's own option to keep the staged ones says: that one does not show here.</summary>
    [RelayCommand(CanExecute = nameof(CanStashChanges))]
    private Task StashChangesAsync() => RunGitAsync(() => Git.PutAsideAsync(keepStaged: false, CancellationToken.None));

    // ------------------------------------------------------------------ Worktrees

    private bool CanAddWorktree(GitBranchRow? row) => CanAct && row is { IsCurrent: false, IsElsewhere: false };

    /// <summary>Checks a listed branch out in a new worktree and opens it in a window of its own.</summary>
    [RelayCommand(CanExecute = nameof(CanAddWorktree))]
    private Task AddWorktreeAsync(GitBranchRow? row) => row is null ? Task.CompletedTask : AddWorktreeAsync(row.WorktreeChoice, row.WorktreeChoice.LocalName);

    /// <summary>Creates the typed branch in a new worktree, leaving this window on its own branch.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateBranch))]
    private Task CreateInWorktreeAsync() => AddWorktreeAsync(GitWorktreeBranchChoice.NewBranch, NewName);

    private async Task AddWorktreeAsync(GitWorktreeBranchChoice choice, string branch)
    {
        var (root, start, worktrees) = (Git.RepositoryRoot!, StartPoint ?? "HEAD", _worktrees);
        // Beside the main worktree, whichever one this window is in: worktrees of a worktree would nest folder in folder.
        var folder = GitWorktreePlan.SuggestFolder(worktrees.Count > 0 ? worktrees[0].Path : root, branch);
        if (await Task.Run(() => GitWorktreePlan.FolderProblem(folder, root, worktrees)) is { } problem)
        {
            Error = $"{folder}: {problem}";
            return;
        }
        var arguments = GitWorktreePlan.AddArguments(choice, folder, branch, start);
        if (await ChangeAsync("Create worktree for " + branch, token => _service.RunWorktreeCommandAsync(root, arguments, token), changesFiles: false)) await OpenAsync(folder, newWindow: true);
    }

    private bool CanOpenWorktree(GitWorktreeRow? row) => CanAct && row is not null && row.State.OpenHereProblem is null;

    [RelayCommand(CanExecute = nameof(CanOpenWorktree))]
    private Task OpenWorktreeAsync(GitWorktreeRow? row) => row is null ? Task.CompletedTask : OpenAsync(row.Path, newWindow: false);

    [RelayCommand(CanExecute = nameof(CanOpenWorktree))]
    private Task OpenWorktreeInNewWindowAsync(GitWorktreeRow? row) => row is null ? Task.CompletedTask : OpenAsync(row.Path, newWindow: true);

    private async Task OpenAsync(string worktree, bool newWindow)
    {
        ClearRefusal();
        var (current, root) = (_host.WorkspacePath, Git.RepositoryRoot);
        var workspace = await Task.Run(() => GitWorktreePlan.WorkspaceIn(worktree, current, root));
        if (workspace is null)
        {
            Error = $"No solution or project was found in {GitWorktreePaths.Normalize(worktree)}: not at the same place as this window's, nor at its top.";
            Reopen();
            return;
        }
        IsOpen = false;
        if (!newWindow)
        {
            await _host.OpenWorktreeHereAsync(workspace);
            return;
        }
        try
        {
            _host.OpenWorktreeInNewWindow(workspace);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            Error = "Another window could not start: " + exception.Message;
            Reopen();
        }
    }

    /// <summary>The Git pane has the rest: merge, rename and delete a branch, look into a stash, lock and remove a worktree.</summary>
    [RelayCommand]
    private Task ShowMoreAsync()
    {
        IsOpen = false;
        return _host.ShowGitTabAsync(IsStashes ? GitViewModel.StashesTab : GitViewModel.BranchesTab);
    }

    // ------------------------------------------------------------------ Running an action

    private Task RunGitAsync(IAsyncRelayCommand command) => RunGitAsync(() => command.ExecuteAsync(null));

    /// <summary>Runs an action of the Git pane. The popup says why it did not work, as the pane may not be on screen.</summary>
    private async Task RunGitAsync(Func<Task> action)
    {
        ClearRefusal();
        var conflicts = Git.ConflictCount;
        await action();
        Error = Git.Error;
        if (HasError) Reopen();
        else await ShowConflictsAsync(conflicts);
    }

    /// <summary>
    /// Changes that were put back or pulled in can conflict with the files there. That is no failure to Git, but the files now hold
    /// conflict markers, so the pane that resolves them opens.
    /// </summary>
    private Task ShowConflictsAsync(int before)
    {
        if (Git.ConflictCount <= before) return Task.CompletedTask;
        IsOpen = false;
        return _host.ShowGitTabAsync(GitViewModel.ChangesTab);
    }

    private void ClearRefusal()
    {
        Error = "";
        _refused = null;
        IsBlockedByChanges = false;
    }

    /// <summary>
    /// Runs a change as the Git pane's one action and closes the popup when it worked. When it did not, the popup says why; for a
    /// refusal because of uncommitted changes it also offers what to do with them. True when the change was made.
    /// </summary>
    private async Task<bool> ChangeAsync(string label, Func<CancellationToken, Task<string>> action, bool changesFiles = true)
    {
        ClearRefusal();
        var conflicts = Git.ConflictCount;
        var done = false;
        await Operations.MutateAsync(label, async token =>
        {
            try
            {
                var output = await action(token);
                done = true;
                return output;
            }
            catch (InvalidOperationException exception) when (GitLocalChanges.Is(exception))
            {
                _refused = action;
                _refusedLabel = label;
                throw;
            }
        }, CancellationToken.None, changesFiles, save: changesFiles);
        if (done)
        {
            IsOpen = false;
            await ShowConflictsAsync(conflicts);
            return true;
        }
        IsBlockedByChanges = _refused is not null;
        Error = IsBlockedByChanges ? "You have uncommitted changes. Bring them to the other branch, or leave them here in a stash." : Git.Error;
        if (HasError) Reopen();
        return false;
    }

    /// <summary>
    /// Shows the popup with what it said and what was typed, without starting over as opening it does. A question that was asked on
    /// the way, such as whether to save, closes it.
    /// </summary>
    private void Reopen()
    {
        if (IsOpen) return;
        var (error, blocked, refused, text, start) = (Error, IsBlockedByChanges, _refused, Text, StartPoint);
        IsOpen = true;
        Text = text;
        StartPoint = start;
        _refused = refused;
        Error = error;
        IsBlockedByChanges = blocked;
    }

    public void Dispose()
    {
        Git.PropertyChanged -= GitChanged;
        foreach (var command in RemoteCommands) command.CanExecuteChanged -= RemoteCommandsChanged;
        Git.RepositoryChanged -= HeadMayHaveChanged;
        _read?.Cancel();
        _load?.Cancel();
        _watcher?.Dispose();
    }
}
