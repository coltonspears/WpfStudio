using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.GitRecover;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>The Recover lost work window against a fake of its Git service and of the shell.</summary>
public sealed class GitRecoverViewModelTests
{
    private const string One = "1111111111111111111111111111111111111111", Two = "2222222222222222222222222222222222222222",
        Three = "3333333333333333333333333333333333333333", Stash = "5555555555555555555555555555555555555555";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WpfStudio-RecoverVm", "repo");

    private readonly FakeService _service = new();
    private readonly FakeHost _host = new();

    public GitRecoverViewModelTests()
    {
        // trunk was reset from Three back to One: Three and Two are on no branch now.
        _service.Log = Log(Entry(0, One, "reset: moving to HEAD~2", "First"), Entry(1, Three, "commit: Three", "Three", lost: true),
            Entry(2, Two, "commit: Two", "Two", lost: true), Entry(3, One, "commit (initial): First", "First"));
    }

    private static GitRecoverEntry Entry(int index, string id, string reflogSubject, string subject, bool lost = false)
    {
        var (action, badge) = GitRecoverReflog.Classify(reflogSubject);
        return new(index, $"HEAD@{{{index}}}", id, action, badge, reflogSubject, DateTimeOffset.Now.AddMinutes(-index), DateTimeOffset.Now.AddDays(-1), subject, index == 3 ? 0 : 1) { IsLost = lost };
    }

    private static GitRecoverLog Log(params GitRecoverEntry[] entries) =>
        new(Root, null, entries, false, ["trunk", "feature/x"], "trunk", entries.Length > 0 ? entries[0].Id : null, IsClean: true, Operation: null, Undo: null);

    private async Task<GitRecoverViewModel> OpenedAsync()
    {
        var model = new GitRecoverViewModel(_service, _host);
        await model.OpenAsync();
        return model;
    }

    private static GitRecoverRow Row(GitRecoverViewModel model, string id) => model.Rows.First(row => row.Id == id);

    [Fact]
    public async Task NothingIsReadUntilTheWindowOpens()
    {
        var model = new GitRecoverViewModel(_service, _host);
        Assert.Empty(_service.Loads);
        await model.OpenAsync();
        Assert.True(model.IsOpen);
        Assert.Equal([true], _host.Overlay);
        Assert.Equal([(string?)null], _service.Loads);
        Assert.Equal(4, model.Rows.Count);
        Assert.Equal(["HEAD · everything checked out, committed or reset", "trunk", "feature/x"], model.Histories.Select(choice => choice.Text));

        model.SelectedHistory = model.Histories[2];
        Assert.Equal("feature/x", _service.Loads[^1]);
        model.CloseCommand.Execute(null);
        Assert.False(model.IsOpen);
        Assert.Equal([true, false], _host.Overlay);
    }

    [Fact]
    public async Task ShowsOnlyTheLostCommitsWhenAsked()
    {
        var model = await OpenedAsync();
        Assert.Equal([One, Three, Two, One], model.Rows.Select(row => row.Id));
        Assert.Equal("HEAD · NEWEST FIRST · 2 NOT ON ANY BRANCH", model.ListCaption);
        Assert.Equal([false, true, true, false], model.Rows.Select(row => row.IsLost));
        Assert.Equal(["reset", "commit", "commit", "commit"], model.Rows.Select(row => row.Badge));
        Assert.Equal("moving to HEAD~2", model.Rows[0].Summary);

        model.Selected = Row(model, Two);
        model.ShowOnlyLost = true;
        Assert.Equal([Three, Two], model.Rows.Select(row => row.Id));
        // The selection survives the filter.
        Assert.Equal(Two, model.Selected?.Id);

        _service.Log = Log(Entry(0, One, "commit (initial): First", "First"));
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Empty(model.Rows);
        Assert.Contains("Clear “Show only lost commits”", model.EmptyText);
        model.ShowOnlyLost = false;
        Assert.Single(model.Rows);
        Assert.Equal("", model.EmptyText);
    }

    [Fact]
    public async Task TheSelectedCommitShowsItsFilesInTheDiffViewer()
    {
        var model = await OpenedAsync();
        model.Selected = Row(model, Three);
        Assert.Equal(Three, model.Details?.Id);
        Assert.Equal("a.txt", Assert.Single(model.Files).Path);
        Assert.Equal("after " + Three, model.Diff?.After);
        Assert.Equal("recovered-3333333", model.NewBranchName);
        model.Selected = null;
        Assert.Null(model.Details);
        Assert.Null(model.Diff);
    }

    [Fact]
    public async Task ActionsAreDisabledWithTheReasonAsTheirTooltip()
    {
        var model = await OpenedAsync();
        Assert.Equal("Choose an entry in the list first.", model.CheckoutProblem);
        Assert.False(model.CheckoutCommand.CanExecute(null));
        Assert.Equal(model.CheckoutProblem, model.CheckoutTip);
        Assert.False(model.CopyShaCommand.CanExecute(null));

        model.Selected = Row(model, Three);
        Assert.Null(model.CheckoutProblem);
        Assert.Null(model.ResetProblem);
        Assert.Null(model.CherryPickProblem);
        Assert.Null(model.CreateBranchProblem);
        Assert.True(model.ResetCommand.CanExecute(null));
        Assert.Contains("Only a dropped stash", model.ApplyStashProblem);
        Assert.False(model.ApplyStashCommand.CanExecute(null));

        model.NewBranchName = "trunk";
        Assert.Contains("already exists", model.CreateBranchProblem);
        Assert.False(model.CreateBranchCommand.CanExecute(null));
        Assert.Equal(model.CreateBranchProblem, model.CreateBranchTip);
        model.NewBranchName = "feature";
        Assert.Contains("feature/x", model.CreateBranchProblem);

        // The branch is already on the newest entry's commit.
        model.Selected = model.Rows[0];
        Assert.Equal("trunk already points at this commit.", model.ResetProblem);
        Assert.Contains("nothing to pick", model.CherryPickProblem);

        // Uncommitted changes stop a checkout and a cherry-pick, not a reset.
        _service.Log = _service.Log with { IsClean = false };
        await model.RefreshCommand.ExecuteAsync(null);
        model.Selected = Row(model, Three);
        Assert.StartsWith("Commit or stash your changes first", model.CheckoutProblem, StringComparison.Ordinal);
        Assert.StartsWith("Commit or stash your changes first", model.CherryPickProblem, StringComparison.Ordinal);
        Assert.Null(model.ResetProblem);

        _service.Log = _service.Log with { IsClean = true, CurrentBranch = null };
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Contains("HEAD is detached", model.ResetProblem);
        Assert.False(model.ResetCommand.CanExecute(null));

        _service.Log = _service.Log with { CurrentBranch = "trunk", Operation = "a rebase" };
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Finish or abort a rebase in the Git pane first.", model.CheckoutProblem);
        Assert.Equal("Finish or abort a rebase in the Git pane first.", model.ResetProblem);
        // A branch can be created and a SHA copied whatever state the repository is in.
        model.NewBranchName = "rescue";
        Assert.Null(model.CreateBranchProblem);
        Assert.Null(model.CopyProblem);
    }

    [Fact]
    public async Task AHardResetAsksTwiceNamingWhatIsLost()
    {
        _service.Impact = new(One, "trunk", [], ["src/Changed.cs"], null, []);
        var model = await OpenedAsync();
        model.Selected = Row(model, Three);
        model.ResetMode = model.ResetModes.Single(mode => mode.Value == GitResetMode.Hard);

        await model.ResetCommand.ExecuteAsync(null);
        Assert.Equal(["Reset trunk (hard)", "Discard uncommitted changes"], _host.Confirms.Select(confirm => confirm.Title));
        Assert.Contains("Move trunk from 1111111 to 3333333 “Three”?", _host.Confirms[0].Message);
        Assert.Contains("src/Changed.cs", _host.Confirms[1].Message);
        Assert.Contains("Git cannot bring these back", _host.Confirms[1].Message);
        Assert.Equal((GitResetMode.Hard, Three, One), Assert.Single(_service.Resets));
        Assert.Equal(Path.GetFullPath(Path.Combine(Root, "src/Changed.cs")), Assert.Single(_host.Discarded));
        Assert.Equal(["Reset trunk (hard) to 3333333"], _host.Actions);
        Assert.Equal("trunk now points at 3333333.", model.Status);

        // Hard asks twice even with nothing uncommitted; declining either answer changes nothing.
        _service.Impact = _service.Impact with { ChangedFiles = [] };
        _host.Confirms.Clear();
        _host.Answers.Enqueue(true);
        _host.Answers.Enqueue(false);
        await model.ResetCommand.ExecuteAsync(null);
        Assert.Equal(2, _host.Confirms.Count);
        Assert.Contains("none are discarded", _host.Confirms[1].Message);
        _host.Confirms.Clear();
        _host.Answers.Enqueue(false);
        await model.ResetCommand.ExecuteAsync(null);
        Assert.Single(_host.Confirms);
        Assert.Single(_service.Resets);
        Assert.Equal("Nothing was reset.", model.Status);

        // A mixed reset asks once.
        model.ResetMode = model.ResetModes.Single(mode => mode.Value == GitResetMode.Mixed);
        _host.Confirms.Clear();
        await model.ResetCommand.ExecuteAsync(null);
        Assert.Single(_host.Confirms);
        Assert.Equal(GitResetMode.Mixed, _service.Resets[^1].Mode);
    }

    [Fact]
    public async Task AHardResetThatWouldWriteOverUntrackedFilesIsRefusedBeforeAsking()
    {
        _service.Impact = new(One, "trunk", [], [], null, ["build.log"]);
        var model = await OpenedAsync();
        model.Selected = Row(model, Three);
        model.ResetMode = model.ResetModes.Single(mode => mode.Value == GitResetMode.Hard);
        await model.ResetCommand.ExecuteAsync(null);
        Assert.Empty(_host.Confirms);
        Assert.Empty(_service.Resets);
        Assert.Contains("build.log", model.Error);
    }

    [Fact]
    public async Task TheUndoBarNamesTheLastActionAndUndoesItAfterSayingWhatMoves()
    {
        var undo = new GitRecoverUndo(GitRecoverAction.Reset, "trunk", One, "First", Three, "Three");
        _service.Log = _service.Log with { Undo = undo };
        var model = await OpenedAsync();
        Assert.True(model.HasUndo);
        Assert.Equal("Undo reset", model.UndoLabel);
        Assert.Equal("The last Git action was a reset on trunk. Undo it to move trunk back to 3333333 “Three”, where it was before.", model.UndoText);
        Assert.True(model.UndoCommand.CanExecute(null));

        _host.Answers.Enqueue(false);
        await model.UndoCommand.ExecuteAsync(null);
        Assert.Empty(_service.Undos);
        Assert.Equal("Nothing was undone.", model.Status);

        await model.UndoCommand.ExecuteAsync(null);
        Assert.Equal(("Undo reset", undo.ConfirmText), _host.Confirms[^1]);
        Assert.StartsWith("Move trunk from 1111111 “First” back to 3333333 “Three”, where it was before the reset?", undo.ConfirmText, StringComparison.Ordinal);
        Assert.Equal(undo, Assert.Single(_service.Undos));

        _service.Log = _service.Log with { Undo = null };
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.False(model.HasUndo);
        Assert.Equal("There is nothing to undo.", model.UndoProblem);
    }

    [Fact]
    public async Task FindsDroppedStashesAndAppliesOne()
    {
        _service.Stashes = [new(Stash, 3, DateTimeOffset.Now, "On trunk: halfway there")];
        var model = await OpenedAsync();
        await model.FindDroppedStashesCommand.ExecuteAsync(null);
        Assert.True(model.ShowsStashes);
        var row = Assert.Single(model.Rows);
        Assert.Equal(("stash", "trunk · halfway there (with untracked files)", true), (row.Badge, row.Summary, row.IsLost));
        Assert.Equal("Found 1 dropped stash.", model.Status);

        model.Selected = row;
        Assert.Null(model.ApplyStashProblem);
        Assert.Contains("stash", model.CherryPickProblem);
        Assert.Contains("stash", model.ResetProblem);
        await model.ApplyStashCommand.ExecuteAsync(null);
        Assert.Equal([Stash], _service.Applied);

        model.ShowHistoryCommand.Execute(null);
        Assert.Equal(4, model.Rows.Count);
    }

    [Fact]
    public async Task AnotherGitActionRunningIsSaidInsteadOfFailingSilently()
    {
        _host.Busy = true;
        var model = await OpenedAsync();
        model.Selected = Row(model, Three);
        await model.CherryPickCommand.ExecuteAsync(null);
        Assert.Equal("Another Git action is running. Try again when it finishes.", model.Error);
        Assert.Empty(_service.Picks);
    }

    [Fact]
    public async Task CreatesABranchCopiesTheShaAndShowsConflictsInTheGitPane()
    {
        var model = await OpenedAsync();
        model.Selected = Row(model, Two);
        model.NewBranchName = "rescue";
        await model.CreateBranchCommand.ExecuteAsync(null);
        Assert.Equal(("rescue", Two), Assert.Single(_service.Branches));
        Assert.Equal("", model.NewBranchName);

        model.CopyShaCommand.Execute(null);
        Assert.Equal([Two], _host.Copied);
        Assert.Equal($"Copied {Two}.", model.Status);

        _service.PickResult = "CONFLICT (content)\nResolve the conflicts in the Git pane, then choose Continue there.";
        await model.CherryPickCommand.ExecuteAsync(null);
        Assert.Equal((Two, 1), Assert.Single(_service.Picks));
        Assert.Equal(1, _host.GitPaneShown);
    }

    [Fact]
    public async Task OutsideARepositoryTheWindowSaysWhy()
    {
        _service.Repository = new(null, "This workspace is not in a Git repository, so there is no history to recover.");
        var model = await OpenedAsync();
        Assert.Empty(model.Rows);
        Assert.Equal("This workspace is not in a Git repository, so there is no history to recover.", model.EmptyText);
        Assert.False(model.FindDroppedStashesCommand.CanExecute(null));
        Assert.Empty(_service.Loads);
    }

    private sealed class FakeService : IGitRecoverService
    {
        public GitRecoverRepository Repository = new(Root, null);
        public GitRecoverLog Log = null!;
        public IReadOnlyList<GitRecoverStash> Stashes = [];
        public GitRecoverResetImpact Impact = new(One, "trunk", ["3333333 Three"], [], null, []);
        public string PickResult = "Picked.";
        public readonly List<string?> Loads = [];
        public readonly List<(GitResetMode Mode, string Commit, string ExpectedHead)> Resets = [];
        public readonly List<GitRecoverUndo> Undos = [];
        public readonly List<string> Applied = [];
        public readonly List<(string Commit, int Parents)> Picks = [];
        public readonly List<(string Name, string Commit)> Branches = [];

        public Task<GitRecoverRepository> FindRepositoryAsync(string? workspacePath, CancellationToken cancellationToken) => Task.FromResult(Repository);

        public Task<GitRecoverLog> LoadAsync(string root, string? branch, int limit, CancellationToken cancellationToken)
        {
            Loads.Add(branch);
            return Task.FromResult(Log with { Branch = branch });
        }

        public Task<IReadOnlyList<GitRecoverStash>> FindDroppedStashesAsync(string root, CancellationToken cancellationToken) => Task.FromResult(Stashes);
        public Task<string?> BranchNameProblemAsync(string root, string name, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<string> CreateBranchAsync(string root, string name, string commit, CancellationToken cancellationToken)
        {
            Branches.Add((name, commit));
            return Task.FromResult($"Created the branch {name}.");
        }

        public Task<string> CheckoutAsync(string root, string commit, CancellationToken cancellationToken) => Task.FromResult("Checked out.");
        public Task<GitRecoverResetImpact> GetResetImpactAsync(string root, string commit, bool hard, CancellationToken cancellationToken) => Task.FromResult(Impact);

        public Task<string> ResetAsync(string root, GitResetMode mode, string commit, string expectedHead, CancellationToken cancellationToken)
        {
            Resets.Add((mode, commit, expectedHead));
            return Task.FromResult($"trunk now points at {commit[..7]}.");
        }

        public Task<string> CherryPickAsync(string root, string commit, int parentCount, CancellationToken cancellationToken)
        {
            Picks.Add((commit, parentCount));
            return Task.FromResult(PickResult);
        }

        public Task<string> ApplyStashAsync(string root, string commit, CancellationToken cancellationToken)
        {
            Applied.Add(commit);
            return Task.FromResult("Applied.");
        }

        public Task<string> UndoAsync(string root, GitRecoverUndo undo, CancellationToken cancellationToken)
        {
            Undos.Add(undo);
            return Task.FromResult("Undone.");
        }
    }

    private sealed class FakeHost : IGitRecoverHost
    {
        public bool Busy;
        public readonly Queue<bool> Answers = new();
        public readonly List<(string Title, string Message)> Confirms = [];
        public readonly List<string> Actions = [];
        public readonly List<string> Discarded = [];
        public readonly List<string> Copied = [];
        public readonly List<bool> Overlay = [];
        public int GitPaneShown;

        public string? WorkspacePath => Path.Combine(Root, "App.sln");

        public async Task<GitRecoverOutcome> RunGitActionAsync(string label, Func<CancellationToken, Task<string>> action, bool changesWorkspaceFiles, bool saveFirst, CancellationToken cancellationToken)
        {
            if (Busy) return new(GitRecoverOutcomeKind.Busy, "");
            Actions.Add(label);
            try
            {
                return new(GitRecoverOutcomeKind.Done, await action(cancellationToken));
            }
            catch (InvalidOperationException exception)
            {
                return new(GitRecoverOutcomeKind.Failed, exception.Message);
            }
        }

        public Task<bool> SaveOpenDocumentsAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        public Task BeforeDiscardAsync(IReadOnlyList<string> fullPaths, CancellationToken cancellationToken)
        {
            Discarded.AddRange(fullPaths);
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Confirms.Add((title, message));
            return Task.FromResult(!Answers.TryDequeue(out var answer) || answer);
        }

        public bool CopyText(string text)
        {
            Copied.Add(text);
            return true;
        }

        public Task<GitCommitDetails> LoadCommitAsync(string root, string id, CancellationToken cancellationToken) =>
            Task.FromResult(new GitCommitDetails(id, [], "Tester", "tester@example.invalid", "2026-01-01T00:00:00+00:00", "Tester", "2026-01-01T00:00:00+00:00", "Subject of " + id[..7],
                [new GitCommitFile("a.txt", null, 'M', 1, 1)]));

        public Task<GitDiff> LoadCommitFileDiffAsync(string root, GitCommitDetails commit, GitCommitFile file, CancellationToken cancellationToken) =>
            Task.FromResult(new GitDiff(file.Path, Path.Combine(root, file.Path), "", "before " + commit.Id, "after " + commit.Id));

        public void ShowGitPane() => GitPaneShown++;
        public void OverlayChanged(bool open) => Overlay.Add(open);
    }
}
