using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>The Worktrees section of the Branches tab against fakes of its Git calls, the Git pane and the shell.</summary>
public sealed class GitWorktreesViewModelTests : IDisposable
{
    private const string Sha = "1a2b3c4d5e6f708192a3b4c5d6e7f80912a3b4c5";
    private readonly string _container = Path.Combine(Path.GetTempPath(), "WpfStudio-WorktreesVm-" + Guid.NewGuid().ToString("N"));
    private readonly string _root, _other, _gone;
    private readonly FakeGit _git = new();
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly FakeHost _host;
    private readonly FakeShell _shell = new();

    public GitWorktreesViewModelTests()
    {
        _host = new FakeHost(_messenger);
        _root = Path.Combine(_container, "repo");
        _other = Path.Combine(_container, "repo.worktrees", "feature-b");
        _gone = Path.Combine(_container, "repo.worktrees", "gone");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_other);
        // Git prints forward slashes; the view model must match them to the paths the Git pane reports.
        _git.List = [new(_root.Replace('\\', '/'), Sha, "refs/heads/main"), new(_other.Replace('\\', '/'), Sha, "refs/heads/feature/b"), new(_gone.Replace('\\', '/'), Sha, "refs/heads/gone", IsPrunable: true, PrunableReason: "gitdir file points to non-existent location")];
        _git.Counts[_git.List[0].Path] = 0;
        _git.Counts[_git.List[1].Path] = 2;
        _host.RepositoryRoot = _root;
        _host.Branch = "main";
        _host.Refs = [Ref("refs/heads/main", GitRefKind.Local), Ref("refs/heads/feature/b", GitRefKind.Local), Ref("refs/heads/gone", GitRefKind.Local), Ref("refs/heads/free", GitRefKind.Local),
            Ref("refs/remotes/origin/main", GitRefKind.Remote), Ref("refs/remotes/origin/remote-only", GitRefKind.Remote)];
    }

    public void Dispose()
    {
        if (Directory.Exists(_container)) Directory.Delete(_container, recursive: true);
    }

    private static GitRefInfo Ref(string name, GitRefKind kind) => new(name, kind, Sha, null, "", "2026-01-01T00:00:00+00:00", "subject", name == "refs/heads/main");

    private async Task<GitWorktreesViewModel> ShownAsync(bool withShell = true)
    {
        // No messenger passed: the section uses the host's, as GitBranchesViewModel builds it in the app.
        var model = new GitWorktreesViewModel(_git, _host) { Shell = withShell ? _shell : null };
        model.Activate();
        await model.WhenLoadedAsync();
        return model;
    }

    [Fact]
    public async Task NothingIsReadUntilTheSectionIsShown()
    {
        var model = new GitWorktreesViewModel(_git, _host, _messenger);
        Assert.Equal(0, _git.ListCalls);
        Assert.Equal("Not read yet", model.Heading);
        model.Activate();
        await model.WhenLoadedAsync();
        Assert.Equal(1, _git.ListCalls);
    }

    [Fact]
    public async Task ListsEachWorktreeWithItsMarksAndChangeCount()
    {
        var model = await ShownAsync();
        Assert.Equal("3 worktrees", model.Heading);
        Assert.Equal(["repo", "feature-b", "gone"], model.Worktrees.Select(row => row.Name));
        Assert.Equal([true, false, false], model.Worktrees.Select(row => row.IsMain));
        Assert.Equal([true, false, false], model.Worktrees.Select(row => row.IsCurrent));
        Assert.Equal([false, false, true], model.Worktrees.Select(row => row.IsMissing));
        Assert.Equal(["no changes", "2 changes", ""], model.Worktrees.Select(row => row.ChangesText));
        Assert.Equal("feature/b", model.Worktrees[1].BranchText);
        Assert.Contains("non-existent", model.Worktrees[2].State.MissingText);
        // A missing worktree is never asked for its changes.
        Assert.Equal(2, _git.CountCalls.Count);
    }

    [Fact]
    public async Task TheFormOffersFreeBranchesAndChecksTheNameAsTyped()
    {
        var model = await ShownAsync();
        model.IsFormOpen = true;
        Assert.Equal(["free", "origin/remote-only", ""], model.BranchChoices.Select(c => c.Name));
        Assert.Equal("free", model.SelectedChoice!.Name);
        Assert.Equal("main", model.StartPoint);
        Assert.Null(model.CreateProblem);
        Assert.True(model.CreateCommand.CanExecute(null));

        model.SelectedChoice = GitWorktreeBranchChoice.NewBranch;
        Assert.True(model.IsNewBranch);
        Assert.Equal("Enter a branch name.", model.CreateProblem);
        Assert.False(model.CreateCommand.CanExecute(null));
        model.NewBranchName = "bad name";
        Assert.Contains("spaces", model.BranchProblem);
        Assert.False(model.CreateCommand.CanExecute(null));
        model.NewBranchName = "feature/b";
        Assert.Contains("already exists", model.BranchProblem);
        model.NewBranchName = "feature/new";
        Assert.Null(model.BranchProblem);
        Assert.True(model.CreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheFolderFollowsTheBranchUntilItIsEdited()
    {
        var model = await ShownAsync();
        model.IsFormOpen = true;
        Assert.Equal(Path.Combine(_container, "repo.worktrees", "free"), model.Folder);
        model.SelectedChoice = model.BranchChoices.Single(c => c.Kind == GitWorktreeBranchKind.Remote);
        Assert.Equal(Path.Combine(_container, "repo.worktrees", "remote-only"), model.Folder);

        var mine = Path.Combine(_container, "my place");
        model.Folder = mine;
        model.SelectedChoice = model.BranchChoices[0];
        Assert.Equal(mine, model.Folder);

        model.Folder = "";
        Assert.Equal(Path.Combine(_container, "repo.worktrees", "free"), model.Folder);
    }

    [Fact]
    public async Task TheFolderIsCheckedAsTyped()
    {
        var model = await ShownAsync();
        model.IsFormOpen = true;
        model.Folder = Path.Combine(_root, "inside");
        Assert.Contains("inside the repository", model.FolderProblem);
        Assert.Equal(model.FolderProblem, model.CreateProblem);
        Assert.False(model.CreateCommand.CanExecute(null));

        File.WriteAllText(Path.Combine(_other, "file.txt"), "x");
        model.Folder = _other;
        Assert.NotNull(model.FolderProblem);

        model.Folder = "\"" + Path.Combine(_container, "quoted from explorer") + "\"";
        Assert.Null(model.FolderProblem);
    }

    [Fact]
    public async Task CreateRunsGitWithTheChosenBranchAndReadsTheListAgain()
    {
        var model = await ShownAsync();
        model.IsFormOpen = true;
        model.OpenWhenReady = false;
        model.SelectedChoice = GitWorktreeBranchChoice.NewBranch;
        model.NewBranchName = "topic";
        model.StartPoint = "origin/main";
        var folder = model.Folder;
        var lists = _git.ListCalls;

        await model.CreateCommand.ExecuteAsync(null);

        Assert.Equal(["worktree", "add", "-b", "topic", "--", folder, "origin/main"], Assert.Single(_git.Commands));
        Assert.Equal(["Create worktree for topic"], _host.Labels);
        Assert.Equal(lists + 1, _git.ListCalls);
        Assert.False(model.IsFormOpen);
        Assert.Equal("", model.Error);
        Assert.Empty(_shell.NewWindows);
    }

    [Fact]
    public async Task EachActionSaysWhyItIsDisabled()
    {
        var model = await ShownAsync();
        Assert.Equal("Select a worktree in the list.", model.RemoveProblem);
        Assert.Null(model.PruneProblem);

        model.Selected = model.Worktrees[0];
        Assert.Contains("main worktree", model.RemoveProblem);
        Assert.Contains("already working in this worktree", model.OpenHereProblem);
        Assert.Contains("main worktree", model.LockProblem);
        Assert.Equal("It is not locked.", model.UnlockProblem);
        Assert.False(model.RemoveCommand.CanExecute(null));
        Assert.Equal(model.RemoveProblem, model.RemoveToolTip);

        model.Selected = model.Worktrees[1];
        Assert.Null(model.RemoveProblem);
        Assert.Null(model.OpenHereProblem);
        Assert.True(model.RemoveCommand.CanExecute(null));

        model.Selected = model.Worktrees[2];
        Assert.Contains("Prune missing", model.RemoveProblem);
        Assert.Contains("missing", model.NewWindowProblem);

        _host.SetBusy(true);
        Assert.Contains("Wait for the Git action", model.PruneProblem);
        Assert.False(model.PruneMissingCommand.CanExecute(null));
        _host.SetBusy(false);
        Assert.True(model.PruneMissingCommand.CanExecute(null));
    }

    [Fact]
    public async Task WithoutTheMainWindowTheShellActionsSaySo()
    {
        var model = await ShownAsync(withShell: false);
        model.Selected = model.Worktrees[1];
        Assert.Contains("main window", model.CopyPathProblem);
        Assert.Contains("main window", model.OpenHereProblem);
        Assert.False(model.OpenInNewWindowCommand.CanExecute(null));
    }

    [Fact]
    public async Task RemoveWithChangesAsksTwiceNamingThemAndForcesOnlyThen()
    {
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];

        _host.Answers.Enqueue(true);
        _host.Answers.Enqueue(false);
        await model.RemoveCommand.ExecuteAsync(null);
        Assert.Equal(["Remove worktree?", "Lose uncommitted changes?"], _host.Titles);
        Assert.Contains("2 uncommitted changes", _host.Messages[0]);
        Assert.Contains("2 uncommitted changes", _host.Messages[1]);
        Assert.Contains("feature/b stays", _host.Messages[0]);
        Assert.Empty(_git.Commands);

        model.Selected = model.Worktrees[1];
        _host.Answers.Enqueue(true);
        _host.Answers.Enqueue(true);
        await model.RemoveCommand.ExecuteAsync(null);
        Assert.Equal(["worktree", "remove", "--force", "--", _git.List[1].Path], Assert.Single(_git.Commands));
    }

    [Fact]
    public async Task RemoveOfACleanWorktreeAsksOnceAndDoesNotForce()
    {
        _git.Counts[_git.List[1].Path] = 0;
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];
        _host.Answers.Enqueue(true);
        await model.RemoveCommand.ExecuteAsync(null);
        Assert.Equal(["Remove worktree?"], _host.Titles);
        Assert.Equal(["worktree", "remove", "--", _git.List[1].Path], Assert.Single(_git.Commands));
    }

    [Fact]
    public async Task DecliningTheFirstQuestionRemovesNothing()
    {
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];
        _host.Answers.Enqueue(false);
        await model.RemoveCommand.ExecuteAsync(null);
        Assert.Single(_host.Titles);
        Assert.Empty(_git.Commands);
    }

    [Fact]
    public async Task AFailedCommandShowsGitsMessageAndTheListIsReadAgain()
    {
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];
        _git.Failure = "fatal: cannot lock: the worktree is busy";
        var lists = _git.ListCalls;
        await model.LockCommand.ExecuteAsync(null);
        Assert.Equal("fatal: cannot lock: the worktree is busy", model.Error);
        Assert.Equal("fatal: cannot lock: the worktree is busy", _host.Error);
        Assert.Equal(lists + 1, _git.ListCalls);
    }

    [Fact]
    public async Task LockPassesTheReasonAndClearsIt()
    {
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];
        model.LockNote = "on the USB drive";
        await model.LockCommand.ExecuteAsync(null);
        Assert.Equal(["worktree", "lock", "--reason", "on the USB drive", "--", _git.List[1].Path], Assert.Single(_git.Commands));
        Assert.Equal("", model.LockNote);

        _git.List = [_git.List[0], _git.List[1] with { IsLocked = true }, _git.List[2]];
        await model.RefreshCommand.ExecuteAsync(null);
        model.Selected = model.Worktrees[1];
        Assert.True(model.UnlockCommand.CanExecute(null));
        Assert.Contains("Unlock it first", model.RemoveProblem);
        await model.UnlockCommand.ExecuteAsync(null);
        Assert.Equal(["worktree", "unlock", "--", _git.List[1].Path], _git.Commands[1]);
    }

    [Fact]
    public async Task PruneShowsTheDryRunBeforePruning()
    {
        var model = await ShownAsync();
        _git.Output = "Removing worktrees/gone: gitdir file points to non-existent location";
        _host.Answers.Enqueue(false);
        await model.PruneMissingCommand.ExecuteAsync(null);
        Assert.Equal(["worktree", "prune", "--dry-run", "--verbose"], Assert.Single(_git.Commands));
        Assert.Contains("worktrees/gone", Assert.Single(_host.Messages));

        _host.Answers.Enqueue(true);
        await model.PruneMissingCommand.ExecuteAsync(null);
        Assert.Equal(["worktree", "prune", "--verbose"], _git.Commands[^1]);
    }

    [Fact]
    public async Task CopyPathUsesTheShell()
    {
        var model = await ShownAsync();
        model.Selected = model.Worktrees[1];
        model.CopyPathCommand.Execute(null);
        Assert.Equal([Path.GetFullPath(_other)], _shell.Copied);
    }

    [Fact]
    public async Task AnotherRepositoryClearsTheListAndReadsItsOwn()
    {
        var model = await ShownAsync();
        var otherRoot = _other;
        _git.List = [new(otherRoot.Replace('\\', '/'), Sha, "refs/heads/feature/b")];
        _host.RepositoryRoot = otherRoot;
        await model.WhenLoadedAsync();
        Assert.Equal(["feature-b"], model.Worktrees.Select(row => row.Name));
        Assert.True(model.Worktrees[0].IsCurrent);
    }

    [Fact]
    public async Task AHiddenSectionDoesNotReadWhenTheRepositoryChanges()
    {
        var model = await ShownAsync();
        model.Deactivate();
        var lists = _git.ListCalls;
        _host.RepositoryRoot = _other;
        await model.WhenLoadedAsync();
        Assert.Equal(lists, _git.ListCalls);
        Assert.Empty(model.Worktrees);
    }

    private sealed class FakeGit : IGitWorktreeService
    {
        public IReadOnlyList<GitWorktreeInfo> List { get; set; } = [];
        public Dictionary<string, int> Counts { get; } = [];
        public List<string> CountCalls { get; } = [];
        public List<IReadOnlyList<string>> Commands { get; } = [];
        public int ListCalls { get; private set; }
        public string? Failure { get; set; }
        public string Output { get; set; } = "";

        public Task<IReadOnlyList<GitWorktreeInfo>> ListWorktreesAsync(string root, CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(List);
        }

        public Task<int> CountWorktreeChangesAsync(string worktreePath, CancellationToken cancellationToken)
        {
            CountCalls.Add(worktreePath);
            return Task.FromResult(Counts.TryGetValue(worktreePath, out var count) ? count : 0);
        }

        public Task<string> RunWorktreeCommandAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            if (Failure is not null) return Task.FromException<string>(new InvalidOperationException(Failure));
            Commands.Add(arguments);
            return Task.FromResult(Output);
        }
    }

    private sealed class FakeShell : IGitWorktreeShell
    {
        public List<string> Copied { get; } = [];
        public List<string> NewWindows { get; } = [];
        public string? WorkspacePath => null;
        public Task OpenWorktreeHereAsync(string workspacePath) => Task.CompletedTask;
        public void OpenWorktreeInNewWindow(string workspacePath) => NewWindows.Add(workspacePath);

        public bool CopyWorktreeText(string text)
        {
            Copied.Add(text);
            return true;
        }

        public Task<string?> BrowseWorktreeFolderAsync(string? initialDirectory) => Task.FromResult<string?>(null);
    }

    /// <summary>The Git pane as the section sees it: one action at a time, failures shown in its error line, answers queued by the test.</summary>
    private sealed class FakeHost(IMessenger messenger) : IGitOperationHost
    {
        private bool _busy;

        public string? RepositoryRoot
        {
            get;
            set
            {
                field = value;
                Changed();
            }
        }

        public string Branch
        {
            get;
            set
            {
                field = value;
                Changed();
            }
        } = "";

        public GitRemote? Remote => null;
        public bool CanOperate => RepositoryRoot is not null && !_busy;
        public int WorkspaceVersion => 0;
        public IReadOnlyList<GitRefInfo> Refs { get; set; } = [];
        public IMessenger Messenger => messenger;
        public string Error { get; private set; } = "";
        public List<string> Labels { get; } = [];
        public Queue<bool> Answers { get; } = [];
        public List<string> Titles { get; } = [];
        public List<string> Messages { get; } = [];

        public void SetBusy(bool busy)
        {
            _busy = busy;
            Changed("IsBusy");
        }

        private void Changed([CallerMemberName] string? name = null) => messenger.Send(new GitRepositoryChangedMessage(this, name));

        public void ReportStatus(string status) { }
        public void ReportError(string error) => Error = error;
        public Task RunAsync(string label, Func<CancellationToken, Task> action, CancellationToken cancel) => action(cancel);
        public Task MutateAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool changesWorkspaceFiles) => MutateAsync(label, action, cancel, changesWorkspaceFiles, save: false);

        public async Task MutateAsync(string label, Func<CancellationToken, Task<string>> action, CancellationToken cancel, bool changesWorkspaceFiles, bool save)
        {
            Labels.Add(label);
            Error = "";
            SetBusy(true);
            try
            {
                await action(cancel);
            }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException exception)
            {
                Error = exception.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        public Task<bool> SaveOpenDocumentsAsync(CancellationToken cancellationToken) => Task.FromResult(true);
        public void OpenFile(string path) { }
        public void OpenUrl(string url) { }
        public void ShowHistoryTab() { }

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Titles.Add(title);
            Messages.Add(message);
            return Task.FromResult(Answers.Count > 0 && Answers.Dequeue());
        }

        public Task BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken) => Task.CompletedTask;
        public void ShowCompare(string reference, string? path) { }
    }
}
