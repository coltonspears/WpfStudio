using System.Diagnostics;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The branch section of the status bar against real repositories, with a fake of the shell around it.</summary>
public sealed class BranchStatusTests
{
    [Fact]
    public async Task TheBranchShowsWithoutTheGitPaneBeingLoadedAndFollowsACheckoutMadeElsewhere()
    {
        using var f = await Fixture.CreateAsync();
        await f.OpenAsync();
        Assert.Equal("main", f.Status.Branch);
        Assert.Null(f.Status.WorktreeName);
        Assert.Equal(0, f.Loads);

        await f.RunAsync("switch", "-q", "-c", "feature/elsewhere");
        await UntilAsync(() => f.Status.Branch == "feature/elsewhere");
        Assert.Equal(0, f.Loads);

        await f.RunAsync("switch", "-q", "--detach");
        await UntilAsync(() => f.Status.Branch!.StartsWith("detached at ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRepositoryIsKnownWithoutTheGitPaneBeingLoaded()
    {
        using var f = await Fixture.CreateAsync();

        await f.OpenAsync();
        var opened = f.Status.RepositoryRoot;
        f.Status.WorkspaceChanged(null);

        Assert.NotNull(opened);
        Assert.True(Path.Exists(Path.Combine(opened, ".git")));
        Assert.Null(f.Status.RepositoryRoot);
        Assert.Equal(0, f.Loads);
    }

    [Fact]
    public async Task OutsideARepositoryThereIsNoBranch()
    {
        using var f = await Fixture.CreateAsync();
        await f.OpenAsync();
        Assert.True(f.Status.HasBranch);
        f.Status.WorkspaceChanged(null);
        Assert.False(f.Status.HasBranch);
    }

    [Fact]
    public async Task ListsLocalBranchesThenRemoteOnesAndSwitches()
    {
        using var f = await Fixture.CreateAsync();
        await f.RunAsync("branch", "feature/a");
        await f.AddRemoteBranchAsync("remote-only");
        await f.OpenPopupAsync();
        Assert.Equal(["main", "feature/a", "origin/remote-only"], f.Status.Branches.Select(row => row.Name));
        Assert.Equal(["current", "", "remote"], f.Status.Branches.Select(row => row.Mark));
        Assert.Equal("No uncommitted changes · No upstream", f.Status.Summary);
        Assert.False(f.Status.UseBranchCommand.CanExecute(f.Status.Branches[0]));

        await f.Status.UseBranchCommand.ExecuteAsync(f.Status.Branches[1]);
        Assert.False(f.Status.IsOpen);
        Assert.Equal("feature/a", f.Git.Branch);
        await UntilAsync(() => f.Status.Branch == "feature/a");

        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Status.Branches.Single(row => row.IsRemote));
        Assert.Equal("remote-only", f.Git.Branch);
        Assert.Equal("origin/remote-only", f.Git.Upstream);
    }

    [Fact]
    public async Task TypingFindsABranchOrOffersToCreateOneAndChangesComeAlong()
    {
        using var f = await Fixture.CreateAsync();
        await f.RunAsync("branch", "feature/a");
        await f.WriteAsync("file.cs", "edited\n");
        await f.OpenPopupAsync();
        Assert.StartsWith("1 uncommitted change ·", f.Status.Summary);

        f.Status.Text = "feat";
        Assert.Equal(["feature/a"], f.Status.Branches.Select(row => row.Name));
        Assert.True(f.Status.OffersNewBranch);
        f.Status.Text = "feature/a";
        Assert.False(f.Status.OffersNewBranch);
        f.Status.Text = "two words";
        Assert.Contains("space", f.Status.NewNameProblem);
        Assert.False(f.Status.CreateBranchCommand.CanExecute(null));

        f.Status.Text = "feature/new";
        Assert.Equal("main", f.Status.StartPoint);
        await f.Status.CreateBranchCommand.ExecuteAsync(null);
        Assert.Equal("", f.Status.Error);
        Assert.Equal("feature/new", f.Git.Branch);
        Assert.Equal("edited\n", await f.ReadAsync("file.cs"));
        Assert.False(f.Status.IsOpen);
    }

    [Fact]
    public async Task ASwitchBlockedByChangesCanCarryThemAlong()
    {
        using var f = await Fixture.CreateAsync();
        await f.BranchWithOtherFileAsync("feature/a");
        await f.WriteAsync("file.cs", "edited\n");
        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));
        Assert.True(f.Status.IsBlockedByChanges);
        Assert.True(f.Status.IsOpen);
        Assert.Contains("uncommitted changes", f.Status.Error);
        Assert.Equal("main", f.Git.Branch);

        await f.Status.CarryChangesCommand.ExecuteAsync(null);
        Assert.Equal("", f.Status.Error);
        Assert.Equal("feature/a", f.Git.Branch);
        Assert.Equal("edited\n", await f.ReadAsync("file.cs"));
        Assert.Empty(f.Git.Stashes);
    }

    [Fact]
    public async Task ASwitchBlockedByChangesCanLeaveThemInAStashThatPopsLater()
    {
        using var f = await Fixture.CreateAsync();
        await f.BranchWithOtherFileAsync("feature/a");
        await f.WriteAsync("file.cs", "edited\n");
        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));
        await f.Status.StashAndContinueCommand.ExecuteAsync(null);
        Assert.Equal("feature/a", f.Git.Branch);
        Assert.Equal("original\n", await f.ReadAsync("file.cs"));
        Assert.Equal("Stashes (1)", f.Status.StashesLabel);
        Assert.Contains("From main", f.Git.Stashes[0].Message);

        await f.OpenPopupAsync();
        await f.Status.PopStashCommand.ExecuteAsync(f.Git.Stashes[0]);
        Assert.Equal("", f.Status.Error);
        Assert.Equal("edited\n", await f.ReadAsync("file.cs"));
        Assert.Equal("Stashes", f.Status.StashesLabel);
    }

    [Fact]
    public async Task CarriedChangesThatConflictStayInTheStash()
    {
        using var f = await Fixture.CreateAsync();
        await f.RunAsync("switch", "-q", "-c", "feature/a");
        await f.WriteAsync("file.cs", "theirs\n");
        await f.RunAsync("commit", "-q", "-am", "theirs");
        await f.RunAsync("switch", "-q", "main");
        await f.WriteAsync("file.cs", "mine\n");
        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));
        await f.Status.CarryChangesCommand.ExecuteAsync(null);
        Assert.Equal("feature/a", f.Git.Branch);
        Assert.Single(f.Git.Stashes);
        Assert.Contains(f.Git.Unstaged.Concat(f.Git.Staged), change => change.IsConflict);
        // The files hold conflict markers now, so the pane that resolves them opens in place of the popup.
        Assert.Equal(GitViewModel.ChangesTab, Assert.Single(f.ShownTabs));
        Assert.False(f.Status.IsOpen);
    }

    [Fact]
    public async Task CarriedChangesKeepWhatWasStaged()
    {
        using var f = await Fixture.CreateAsync();
        await f.BranchWithOtherFileAsync("feature/a");
        await f.WriteAsync("file.cs", "staged\n");
        await f.RunAsync("add", "file.cs");
        await f.WriteAsync("file.cs", "staged\nand more\n");
        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));
        await f.Status.CarryChangesCommand.ExecuteAsync(null);
        Assert.Equal("feature/a", f.Git.Branch);
        Assert.Equal("file.cs", Assert.Single(f.Git.Staged).Path);
        Assert.Equal("file.cs", Assert.Single(f.Git.Unstaged).Path);
        Assert.Equal("staged\nand more\n", await f.ReadAsync("file.cs"));
        await f.RunAsync("checkout", "-q", "file.cs");
        Assert.Equal("staged\n", await f.ReadAsync("file.cs"));
    }

    [Fact]
    public async Task ChangesInASubmoduleAreNotMistakenForAStash()
    {
        using var f = await Fixture.CreateAsync();
        await f.AddSubmoduleAsync("lib");
        await f.BranchWithOtherFileAsync("feature/a");
        await f.WriteAsync("file.cs", "older work\n");
        await f.RunAsync("stash", "push", "-q", "-m", "older");
        await f.WriteAsync("lib/file.cs", "edited in the submodule\n");
        await f.OpenPopupAsync();
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));
        Assert.True(f.Status.IsBlockedByChanges);

        await f.Status.CarryChangesCommand.ExecuteAsync(null);
        Assert.Contains("submodule", f.Status.Error);
        Assert.Equal("older", Assert.Single(f.Git.Stashes).Message);
        Assert.Equal("original\n", await f.ReadAsync("file.cs"));
        Assert.Equal("edited in the submodule\n", await f.ReadAsync("lib/file.cs"));
        Assert.Equal("main", f.Git.Branch);
    }

    [Fact]
    public async Task ANewBranchStartsFromTheBranchThatIsCurrentByThen()
    {
        using var f = await Fixture.CreateAsync();
        await f.BranchWithOtherFileAsync("feature/a");
        await f.OpenPopupAsync();
        Assert.Equal("main", f.Status.StartPoint);
        await f.Status.UseBranchCommand.ExecuteAsync(f.Row("feature/a"));

        await f.OpenPopupAsync();
        Assert.Equal("feature/a", f.Status.StartPoint);
        f.Status.Text = "feature/b";
        await f.Status.CreateBranchCommand.ExecuteAsync(null);
        Assert.Equal("feature/b", f.Git.Branch);
        Assert.Equal("other\n", await f.ReadAsync("other.cs"));
    }

    [Fact]
    public async Task AFailedFetchSaysWhyInThePopup()
    {
        using var f = await Fixture.CreateAsync();
        await f.AddRemoteBranchAsync("shared");
        await f.RunAsync("remote", "set-url", "origin", Path.Combine(f.Container, "moved away.git"));
        await f.OpenPopupAsync();
        await f.Status.FetchCommand.ExecuteAsync(null);
        Assert.Contains("moved away.git", f.Status.Error);
        Assert.True(f.Status.IsOpen);

        await f.RunAsync("remote", "set-url", "origin", Path.Combine(f.Container, "remote.git"));
        await f.Status.FetchCommand.ExecuteAsync(null);
        Assert.Equal("", f.Status.Error);
    }

    [Fact]
    public async Task AWindowThatCannotStartIsReportedWithWhatWasTypedKept()
    {
        using var f = await Fixture.CreateAsync();
        await f.OpenPopupAsync();
        f.WindowProblem = "no room";
        f.Status.Text = "feature/side";
        await f.Status.CreateInWorktreeCommand.ExecuteAsync(null);
        Assert.True(f.Status.IsOpen);
        Assert.Contains("no room", f.Status.Error);
        Assert.Equal("feature/side", f.Status.Text);
        await UntilAsync(() => !f.Status.IsLoading);
    }

    [Fact]
    public async Task WorktreesAreReadOnceGitHasFinishedOpeningTheRepository()
    {
        using var f = await Fixture.CreateAsync();
        await f.RunAsync("worktree", "add", "-q", "-b", "feature/other", Path.Combine(f.Container, "other tree"));
        await f.OpenAsync();
        // The Git pane is still busy with the solution that was just opened, and turns the popup's refresh away.
        f.AnswersBeforeLoading = true;
        f.Status.IsOpen = true;
        await UntilAsync(() => f.Status.Worktrees.Count == 2 && !f.Status.IsLoading);
        Assert.True(f.Row("feature/other").IsElsewhere);
    }

    [Fact]
    public async Task StashingFromThePopupPutsTheChangesAside()
    {
        using var f = await Fixture.CreateAsync();
        await f.OpenPopupAsync();
        Assert.False(f.Status.StashChangesCommand.CanExecute(null));
        f.Status.IsOpen = false;
        await f.WriteAsync("file.cs", "edited\n");
        await f.OpenPopupAsync();
        f.Status.IsStashes = true;
        f.Git.StashMessage = "half done";
        await f.Status.StashChangesCommand.ExecuteAsync(null);
        Assert.Equal("original\n", await f.ReadAsync("file.cs"));
        Assert.Equal("half done", Assert.Single(f.Git.Stashes).Message);
        Assert.True(f.Status.IsOpen);
    }

    [Fact]
    public async Task ABranchInAnotherWorktreeIsOpenedThere()
    {
        using var f = await Fixture.CreateAsync();
        var other = Path.Combine(f.Container, "other tree");
        await f.RunAsync("worktree", "add", "-q", "-b", "feature/other", other);
        await f.OpenPopupAsync();
        var row = f.Row("feature/other");
        Assert.True(row.IsElsewhere);
        Assert.Equal("in other tree", row.Mark);
        Assert.False(f.Status.AddWorktreeCommand.CanExecute(row));
        await f.Status.UseBranchCommand.ExecuteAsync(row);
        Assert.Equal(Path.Combine(other, "App.sln"), Assert.Single(f.OpenedHere), ignoreCase: true);
        Assert.Equal("main", f.Git.Branch);

        f.Status.WorkspaceChanged(f.OpenedHere[0]);
        await UntilAsync(() => f.Status.WorktreeName == "other tree");
        Assert.Equal("feature/other", f.Status.Branch);
        Assert.Contains("in the worktree other tree", f.Status.ToolTip);
    }

    [Fact]
    public async Task ANewBranchCanGoIntoANewWorktreeWithItsOwnWindow()
    {
        using var f = await Fixture.CreateAsync();
        await f.OpenPopupAsync();
        f.Status.Text = "feature/side";
        await f.Status.CreateInWorktreeCommand.ExecuteAsync(null);
        Assert.Equal("", f.Status.Error);
        var folder = Path.Combine(f.Container, "repository with spaces.worktrees", "feature-side");
        Assert.Equal(Path.Combine(folder, "App.sln"), Assert.Single(f.OpenedInNewWindow), ignoreCase: true);
        Assert.Equal("main", f.Git.Branch);

        await f.OpenPopupAsync();
        f.Status.IsWorktrees = true;
        Assert.Equal("Worktrees (2)", f.Status.WorktreesLabel);
        Assert.Equal([true, false], f.Status.Worktrees.Select(row => row.IsCurrent));
        await UntilAsync(() => f.Status.Worktrees.All(row => row.ChangeCount == 0));
        await f.Status.OpenWorktreeCommand.ExecuteAsync(f.Status.Worktrees[1]);
        Assert.Single(f.OpenedHere);
    }

    private sealed class Fixture : IDisposable, IBranchStatusHost
    {
        private readonly GitService _service = new();
        private bool _loaded;

        private Fixture()
        {
            Git = new(_service, new FakeDesktop());
            Status = new(Git, _service, this);
        }

        public string Container { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-BranchStatus-" + Guid.NewGuid().ToString("N"));
        public string Root => Path.Combine(Container, "repository with spaces");
        public GitViewModel Git { get; }
        public BranchStatusViewModel Status { get; }
        public List<string> OpenedHere { get; } = [];
        public List<string> OpenedInNewWindow { get; } = [];
        public List<int> ShownTabs { get; } = [];
        public int Loads { get; private set; }
        public string? WindowProblem { get; set; }
        public bool AnswersBeforeLoading { get; set; }

        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            Directory.CreateDirectory(f.Root);
            await f.RunAsync("init", "-q", "--initial-branch=main");
            await f.RunAsync("config", "user.name", "WpfStudio test");
            await f.RunAsync("config", "user.email", "wpfstudio-test@example.invalid");
            await f.RunAsync("config", "commit.gpgsign", "false");
            await f.RunAsync("config", "core.autocrlf", "false");
            await f.WriteAsync("file.cs", "original\n");
            await f.WriteAsync("App.sln", "\n");
            await f.RunAsync("add", ".");
            await f.RunAsync("commit", "-q", "-m", "first");
            return f;
        }

        public async Task OpenAsync()
        {
            Status.WorkspaceChanged(((IGitWorktreeShell)this).WorkspacePath);
            await UntilAsync(() => Status.HasBranch);
        }

        public async Task OpenPopupAsync()
        {
            if (!Status.HasBranch) await OpenAsync();
            Status.IsOpen = true;
            await UntilAsync(() => !Status.IsLoading);
            Assert.Equal("", Status.Error);
        }

        public GitBranchRow Row(string name) => Status.Branches.Single(row => row.Name == name);

        public async Task BranchWithOtherFileAsync(string name)
        {
            await RunAsync("switch", "-q", "-c", name);
            await WriteAsync("other.cs", "other\n");
            await RunAsync("add", ".");
            await RunAsync("commit", "-q", "-m", "other");
            await RunAsync("switch", "-q", "main");
        }

        public async Task AddRemoteBranchAsync(string name)
        {
            var remote = Path.Combine(Container, "remote.git");
            await RunAsync("init", "-q", "--bare", "--initial-branch=main", remote);
            await RunAsync("remote", "add", "origin", remote);
            await RunAsync("push", "-q", "origin", "main:" + name);
            await RunAsync("fetch", "-q");
        }

        public async Task AddSubmoduleAsync(string name)
        {
            var library = Path.Combine(Container, "library");
            await RunAsync("clone", "-q", Root, library);
            await RunAsync("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library, name);
            await RunAsync("commit", "-q", "-m", "submodule");
        }

        public Task WriteAsync(string name, string text) => File.WriteAllTextAsync(Path.Combine(Root, name), text);
        public Task<string> ReadAsync(string name) => File.ReadAllTextAsync(Path.Combine(Root, name));

        public async Task RunAsync(params string[] arguments)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, error);
        }

        IUiDispatcher IBranchStatusHost.Dispatcher { get; } = new InlineDispatcher();
        CancellationToken IBranchStatusHost.Lifetime => CancellationToken.None;
        void IBranchStatusHost.ReportBackgroundFault(Exception fault) => Assert.Fail(fault.ToString());

        Task IBranchStatusHost.ShowGitTabAsync(int tab)
        {
            ShownTabs.Add(tab);
            return Task.CompletedTask;
        }

        Task IBranchStatusHost.LoadGitAsync()
        {
            Loads++;
            if (_loaded) return Git.RefreshCommand.ExecuteAsync(null);
            _loaded = true;
            var loading = Git.SetWorkspaceAsync(((IGitWorktreeShell)this).WorkspacePath);
            return AnswersBeforeLoading ? Task.CompletedTask : loading;
        }

        string? IGitWorktreeShell.WorkspacePath => Path.Combine(Root, "App.sln");

        Task IGitWorktreeShell.OpenWorktreeHereAsync(string workspacePath)
        {
            OpenedHere.Add(workspacePath);
            return Task.CompletedTask;
        }

        void IGitWorktreeShell.OpenWorktreeInNewWindow(string workspacePath)
        {
            if (WindowProblem is { } problem) throw new InvalidOperationException(problem);
            OpenedInNewWindow.Add(workspacePath);
        }

        bool IGitWorktreeShell.CopyWorktreeText(string text) => true;
        Task<string?> IGitWorktreeShell.BrowseWorktreeFolderAsync(string? initialDirectory) => Task.FromResult<string?>(null);

        public void Dispose()
        {
            Status.Dispose();
            Git.Dispose();
            foreach (var file in Directory.EnumerateFiles(Container, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Container, recursive: true);
        }
    }
}
