using WpfStudio.App.Features.RebasePlan;
using WpfStudio.Core.Git.RebasePlan;
using A = WpfStudio.Core.Git.RebasePlan.RebasePlanAction;

namespace WpfStudio.Shell.Tests;

/// <summary>The rebase form over a fake runner: what it offers, how the plan and preview follow the rows, and what it asks the runner to do.</summary>
public sealed class RebasePlanViewModelTests
{
    private static RebasePlanCommit C(string id, string message, bool pushed = false) =>
        new(id.PadRight(40, '0'), id, "Ada", "2026-01-01T10:00:00+00:00", message + "\n", 1, pushed);

    private static readonly RebasePlanCommit One = C("aaaaaaa", "Add login", pushed: true), Two = C("bbbbbbb", "Validate input"),
        Three = C("ccccccc", "fixup! Add login"), Four = C("ddddddd", "Write docs");

    private sealed class FakeHost : IRebasePlanHost
    {
        public string? RebasePlanWorkspacePath { get; set; } = @"C:\Repo\App.sln";
        public int Changes, ConflictsShown;
        public string Reported = "";
        public Func<Task<bool>>? Save;
        public string? RebaseBlockedReason { get; set; }
        public Task<bool> SaveBeforeRebaseAsync() => Save?.Invoke() ?? Task.FromResult(true);
        /// <summary>The Git pane is running an action of its own, so it takes no other.</summary>
        public bool GitBusy;
        public readonly List<string> GitOperations = [];

        public async Task<bool> RunAsGitOperationAsync(string label, Func<CancellationToken, Task> action, CancellationToken cancel)
        {
            if (GitBusy) return false;
            GitOperations.Add(label);
            await action(cancel);
            return true;
        }

        public void RebasePlanChangedRepository() => Changes++;
        public void ShowRebaseConflicts() => ConflictsShown++;
        public void ReportRebaseStatus(string text) => Reported = text;
    }

    private sealed class FakeRunner : IRebasePlanRunner
    {
        public RebasePlanRepository Repository = new(@"C:\Repo", "topic", "HEAD", "origin/topic", "origin/main", ["main", "topic"], ["origin/main", "origin/topic"], 12, false, null, "BACKUP");
        public RebasePlanRange Range = new("HEAD", "BASE", true, [One, Two, Three, Four], false);
        public RebasePlanStop? CurrentStop;
        public RebasePlanRequest? Started;
        public RebasePlanOnto? LastOnto;
        public int LastCount;
        public readonly Queue<RebasePlanRunResult> Results = new();
        public readonly List<string> Calls = [];
        /// <summary>When set, answers the range reads instead of <see cref="Range"/>, so a test can hold one back.</summary>
        public Func<RebasePlanOnto, int, Task<RebasePlanRange>>? ReadRange;

        public Task<RebasePlanRepository> ReadRepositoryAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(Repository with { InProgress = CurrentStop });

        public Task<RebasePlanRange> ReadRangeAsync(string root, RebasePlanOnto onto, int lastCount, CancellationToken cancellationToken = default)
        {
            LastOnto = onto;
            LastCount = lastCount;
            return ReadRange?.Invoke(onto, lastCount) ?? Task.FromResult(Range);
        }

        /// <summary>When set, runs in place of the default start, after the request is recorded.</summary>
        public Func<CancellationToken, Task<RebasePlanRunResult>>? Start;

        public Task<RebasePlanRunResult> StartAsync(RebasePlanRequest request, CancellationToken cancellationToken = default)
        {
            Started = request;
            return Start?.Invoke(cancellationToken) ?? Next();
        }

        public Task<RebasePlanRunResult> ContinueAsync(string root, CancellationToken cancellationToken = default)
        {
            Calls.Add("continue");
            return Next();
        }

        public Task<RebasePlanRunResult> SkipAsync(string root, CancellationToken cancellationToken = default)
        {
            Calls.Add("skip");
            return Next();
        }

        public Task AbortAsync(string root, CancellationToken cancellationToken = default)
        {
            Calls.Add("abort");
            CurrentStop = null;
            return Task.CompletedTask;
        }

        public Task<string> UndoAsync(string root, string branch, CancellationToken cancellationToken = default)
        {
            Calls.Add("undo " + branch);
            return Task.FromResult("1234567890abcdef");
        }

        public Task<RebasePlanStop?> ReadStopAsync(string root, CancellationToken cancellationToken = default) => Task.FromResult(CurrentStop);

        private Task<RebasePlanRunResult> Next()
        {
            var result = Results.Count > 0 ? Results.Dequeue() : new RebasePlanRunResult(null, "");
            CurrentStop = result.Stop;
            return Task.FromResult(result);
        }
    }

    private static RebasePlanStop ConflictAt(RebasePlanCommit commit) =>
        new(new("topic", "ONTO", "HEAD", "pick", commit.Id, 2, 4, true, false), RebasePlanStopKind.Conflict, commit.Subject, ["src/App.cs"], "CONFLICT (content)");

    private static async Task<(RebasePlanViewModel Form, FakeRunner Runner, FakeHost Host)> OpenAsync(Action<FakeRunner>? setup = null)
    {
        var runner = new FakeRunner();
        setup?.Invoke(runner);
        var host = new FakeHost();
        var form = new RebasePlanViewModel(runner, host);
        await form.OpenAsync();
        return (form, runner, host);
    }

    [Fact]
    public async Task OntoIsPrefilledWithTheUpstreamAndTheListFollowsIt()
    {
        var (form, runner, _) = await OpenAsync();
        Assert.True(form.IsOpen);
        Assert.Equal("Rebase topic", form.Title);
        Assert.Equal(["origin/topic (upstream)", "origin/main (default branch)", "main", "The last N commits"], form.OntoChoices.Select(choice => choice.Label));
        Assert.Equal("origin/topic", form.Onto!.Ref);
        Assert.Equal("origin/topic", runner.LastOnto!.Ref);
        Assert.Equal([One, Two, Three, Four], form.Rows.Select(row => row.Commit));
        Assert.Equal("pushed: rewriting it needs a force push", form.Rows[0].PushedText);
        Assert.False(form.ShowsLastCount);

        form.Onto = form.OntoChoices[^1];
        Assert.True(form.ShowsLastCount);
        Assert.Equal(5, runner.LastCount);
        Assert.Equal(12, form.LastCountChoices.Count);
        form.LastCount = 3;
        Assert.Equal(3, runner.LastCount);
        Assert.True(runner.LastOnto!.IsLastCommits);
    }

    [Fact]
    public async Task AnUntouchedPlanCannotStartAndSaysWhy()
    {
        var (form, _, _) = await OpenAsync();
        Assert.False(form.StartCommand.CanExecute(null));
        Assert.Equal("The plan does not change anything yet. Choose an action or move a commit.", form.Problem);
    }

    [Fact]
    public async Task ActionsMovesAndResetChangeThePreview()
    {
        var (form, _, _) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        Assert.Equal("3 commits afterwards · 0 rewritten · 1 dropped", form.Summary);
        Assert.True(form.StartCommand.CanExecute(null));

        form.MoveUpCommand.Execute(form.Rows[2]);
        Assert.Equal([One, Three, Two, Four], form.Rows.Select(row => row.Commit));
        Assert.Equal(["Add login", "fixup! Add login", "Validate input"], form.Result.Select(commit => commit.Subject));
        Assert.Same(form.Rows[1], form.SelectedRow);

        // Alt+Down moves the selected row: the command without a row.
        form.MoveDownCommand.Execute(null);
        Assert.Equal([One, Two, Three, Four], form.Rows.Select(row => row.Commit));
        Assert.False(form.MoveUpCommand.CanExecute(form.Rows[0]));
        Assert.False(form.MoveDownCommand.CanExecute(form.Rows[3]));

        form.ResetPlanCommand.Execute(null);
        Assert.All(form.Rows, row => Assert.Equal(A.Pick, row.Action));
        Assert.Equal(4, form.Result.Count);
        Assert.NotNull(form.Problem);
    }

    [Fact]
    public async Task SquashOnTheFirstCommitIsDisabledWithItsReasonAndRefusedIfChosen()
    {
        var (form, _, _) = await OpenAsync();
        var squash = form.Rows[0].Actions.Single(choice => choice.Action == A.Squash);
        Assert.False(squash.IsEnabled);
        Assert.StartsWith("This is the first commit kept", squash.Reason, StringComparison.Ordinal);
        Assert.True(form.Rows[1].Actions.Single(choice => choice.Action == A.Fixup).IsEnabled);

        form.Rows[0].Action = A.Fixup;
        Assert.False(form.StartCommand.CanExecute(null));
        Assert.Equal("aaaaaaa has no earlier commit to fix up into. Pick it, or move it below another commit.", form.Problem);
    }

    [Fact]
    public async Task RewordOpensAPrefilledEditorAndRefusesAnEmptyMessageAsYouType()
    {
        var (form, _, _) = await OpenAsync();
        var row = form.Rows[1];
        Assert.False(row.ShowsMessage);
        row.Action = A.Reword;
        Assert.True(row.ShowsMessage);
        Assert.Equal("New message", row.MessageLabel);
        Assert.Equal("Validate input\n", row.Message);
        Assert.Null(row.MessageProblem);

        row.Message = "  ";
        Assert.Equal("Write a message: an empty one is refused.", row.MessageProblem);
        Assert.False(form.StartCommand.CanExecute(null));
        row.Message = "Validate every input\r\n\r\nWith details.";
        Assert.True(form.StartCommand.CanExecute(null));
        Assert.Equal("Validate every input", form.Result[1].Subject);
    }

    [Fact]
    public async Task SquashPrefillsTheJoinedMessageOnTheCommitItGoesInto()
    {
        var (form, _, _) = await OpenAsync();
        form.Rows[1].Action = A.Squash;
        Assert.True(form.Rows[0].ShowsMessage);
        Assert.Equal("Message of the combined commit", form.Rows[0].MessageLabel);
        Assert.Equal("Add login\n\nValidate input\n", form.Rows[0].Message);
        Assert.False(form.Rows[1].ShowsMessage);
        Assert.Equal("aaaaaaa + bbbbbbb", form.Result[0].SourcesText);
    }

    [Fact]
    public async Task SquashAllFixupsMovesTheFixupUnderItsCommit()
    {
        var (form, _, _) = await OpenAsync();
        form.SquashAllFixupsCommand.Execute(null);
        Assert.Equal([One, Three, Two, Four], form.Rows.Select(row => row.Commit));
        Assert.Equal(A.Fixup, form.Rows[1].Action);
        Assert.Equal("1 fix-up moved under its commit.", form.Status);
        Assert.Equal(3, form.Result.Count);
    }

    [Fact]
    public async Task StartSendsThePlanAndReportsTheRewriteTheForcePushAndOffersUndo()
    {
        var (form, runner, host) = await OpenAsync();
        form.Rows[2].Action = A.Drop;
        form.Rows[0].Action = A.Reword;
        form.Rows[0].Message = "Add the login form";
        await form.StartCommand.ExecuteAsync(null);

        var request = runner.Started!;
        Assert.Equal(("topic", false), (request.Branch, request.Autostash));
        Assert.Equal([A.Reword, A.Pick, A.Drop, A.Pick], request.Steps.Select(step => step.Action));
        Assert.Equal("Add the login form", request.Steps[0].Message);
        Assert.Null(request.Steps[1].Message);
        Assert.StartsWith("Rebased topic: 3 commits rewritten, 1 dropped.", form.Status, StringComparison.Ordinal);
        Assert.Contains("the next push must be forced", form.Status, StringComparison.Ordinal);
        Assert.Equal(form.Status, host.Reported);
        Assert.Equal(1, host.Changes);
        Assert.True(form.CanUndo);

        await form.UndoCommand.ExecuteAsync(null);
        Assert.Equal(["undo topic"], runner.Calls);
        Assert.Equal("The rebase was undone: topic is back at 1234567.", form.Status);
        Assert.False(form.CanUndo);
        Assert.Equal(2, host.Changes);
    }

    [Fact]
    public async Task UndoIsNotOfferedAfterReopeningOnAnotherBranch()
    {
        var (form, runner, _) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);
        Assert.True(form.CanUndo);
        form.CloseCommand.Execute(null);
        await form.OpenAsync();
        Assert.True(form.CanUndo);

        runner.Repository = runner.Repository with { Branch = "other", Upstream = null };
        form.CloseCommand.Execute(null);
        await form.OpenAsync();
        Assert.False(form.CanUndo);
        Assert.False(form.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task AConflictStopShowsWhyAndItsFourCommands()
    {
        var (form, runner, host) = await OpenAsync();
        runner.Results.Enqueue(new(ConflictAt(Two), "CONFLICT (content)"));
        form.Rows[0].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);

        Assert.True(form.IsStopped);
        Assert.False(form.CanPlan);
        Assert.True(form.IsConflict);
        Assert.Contains("Git stopped at bbbbbbb \u201cValidate input\u201d: 1 file has conflicts.", form.Stop!.Description, StringComparison.Ordinal);
        Assert.True(form.ResolveConflictsCommand.CanExecute(null));
        Assert.True(form.ContinueCommand.CanExecute(null));
        Assert.True(form.SkipCommand.CanExecute(null));
        Assert.True(form.AbortCommand.CanExecute(null));
        Assert.False(form.StartCommand.CanExecute(null));

        form.ResolveConflictsCommand.Execute(null);
        Assert.False(form.IsOpen);
        Assert.Equal(1, host.ConflictsShown);

        // Opening again comes back to the stop, which the runner still reports.
        await form.OpenAsync();
        Assert.True(form.IsStopped);
        await form.ContinueCommand.ExecuteAsync(null);
        Assert.Equal(["continue"], runner.Calls);
        Assert.False(form.IsStopped);
        Assert.StartsWith("Rebased topic: 3 commits rewritten, 1 dropped.", form.Status, StringComparison.Ordinal);
        Assert.True(form.CanUndo);
    }

    [Fact]
    public async Task SkipAndAbortGoThroughTheRunner()
    {
        var (form, runner, _) = await OpenAsync(r => r.CurrentStop = ConflictAt(Three));
        Assert.True(form.IsStopped);
        runner.Results.Enqueue(new(ConflictAt(Four), ""));
        await form.SkipCommand.ExecuteAsync(null);
        Assert.Equal(Four.Id, form.Stop!.Progress.StoppedId);
        await form.AbortCommand.ExecuteAsync(null);
        Assert.Equal(["skip", "abort"], runner.Calls);
        Assert.False(form.IsStopped);
        Assert.True(form.CanPlan);
        Assert.Equal("The rebase was aborted; topic is back where it was.", form.Status);
    }

    [Fact]
    public async Task ARebaseInProgressShowsItsStateInsteadOfThePlan()
    {
        var stop = new RebasePlanStop(new("topic", null, null, "pick", Two.Id, 1, 3, true, false), RebasePlanStopKind.CommitFailed, "Validate input", []);
        var (form, _, _) = await OpenAsync(runner => runner.CurrentStop = stop);
        Assert.True(form.IsStopped);
        Assert.False(form.IsConflict);
        Assert.False(form.ResolveConflictsCommand.CanExecute(null));
        Assert.StartsWith("Git applied bbbbbbb", form.Stop!.Description, StringComparison.Ordinal);
        Assert.Empty(form.Rows);
    }

    [Fact]
    public async Task UncommittedChangesTickTheStashChoiceAndTheRequestCarriesIt()
    {
        var (form, runner, _) = await OpenAsync(r => r.Repository = r.Repository with { IsDirty = true });
        Assert.True(form.IsDirty);
        Assert.True(form.Autostash);
        form.Rows[3].Action = A.Drop;
        Assert.Contains(form.Warnings, warning => warning.Contains("stashed first", StringComparison.Ordinal));
        form.Autostash = false;
        Assert.False(form.StartCommand.CanExecute(null));
        Assert.Contains("uncommitted changes", form.Problem, StringComparison.Ordinal);
        form.Autostash = true;
        await form.StartCommand.ExecuteAsync(null);
        Assert.True(runner.Started!.Autostash);
    }

    [Fact]
    public async Task WithoutAWorkspaceOrABranchTheFormSaysWhatToDo()
    {
        var runner = new FakeRunner();
        var host = new FakeHost { RebasePlanWorkspacePath = null };
        var form = new RebasePlanViewModel(runner, host);
        await form.OpenAsync();
        Assert.Equal("Open a solution or folder in a Git repository first.", form.Error);
        Assert.False(form.CanPlan);

        runner.Repository = runner.Repository with { Branch = null };
        host.RebasePlanWorkspacePath = @"C:\Repo";
        await form.OpenAsync();
        Assert.StartsWith("HEAD is detached", form.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunnerRefusalIsShownAndTheFormStaysOnThePlan()
    {
        var refusing = new RefusingRunner(new FakeRunner());
        var refused = new RebasePlanViewModel(refusing, new FakeHost());
        await refused.OpenAsync();
        refused.Rows[3].Action = A.Drop;
        await refused.StartCommand.ExecuteAsync(null);
        Assert.Equal("The branch has changed since the plan was made.", refused.Error);
        Assert.True(refused.CanPlan);
        Assert.False(refused.CanUndo);
    }

    private static readonly RebasePlanRange MainRange = new("HEAD", "MAIN", true, [Two, Four], false);

    [Fact]
    public async Task StartIsOffFromAChangeOfStartingPointUntilItsCommitsAreRead()
    {
        var (form, runner, _) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        Assert.True(form.StartCommand.CanExecute(null));

        var read = new TaskCompletionSource<RebasePlanRange>();
        runner.ReadRange = (_, _) => read.Task;
        form.Onto = form.OntoChoices[1];
        Assert.False(form.StartCommand.CanExecute(null));
        Assert.Equal("Reading the commits for this starting point…", form.Problem);
        // Pressed anyway (a key binding, or a click that raced the button turning off): the old plan does not run.
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);

        read.SetResult(MainRange);
        Assert.Equal([Two, Four], form.Rows.Select(row => row.Commit));
        Assert.Equal("The plan does not change anything yet. Choose an action or move a commit.", form.Problem);

        // The same for the number of commits.
        form.Onto = form.OntoChoices[^1];
        form.Rows[1].Action = A.Drop;
        Assert.True(form.StartCommand.CanExecute(null));
        var last = new TaskCompletionSource<RebasePlanRange>();
        runner.ReadRange = (_, _) => last.Task;
        form.LastCount = 3;
        Assert.False(form.StartCommand.CanExecute(null));
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);
    }

    [Fact]
    public async Task AReadThatFinishesAfterANewerChoiceIsDropped()
    {
        var (form, runner, _) = await OpenAsync();
        var first = new TaskCompletionSource<RebasePlanRange>();
        var second = new TaskCompletionSource<RebasePlanRange>();
        var reads = new Queue<TaskCompletionSource<RebasePlanRange>>([first, second]);
        runner.ReadRange = (_, _) => reads.Dequeue().Task;
        form.Onto = form.OntoChoices[1];
        form.Onto = form.OntoChoices[2];

        second.SetResult(MainRange);
        first.SetResult(new("HEAD", "BASE", true, [One, Two, Three, Four], false));
        Assert.Equal([Two, Four], form.Rows.Select(row => row.Commit));
        form.Rows[1].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);
        Assert.Same(MainRange, runner.Started!.Range);
    }

    [Fact]
    public async Task AStartingPointChangedWhileSavingCancelsTheStart()
    {
        var (form, runner, host) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        host.Save = () =>
        {
            runner.ReadRange = (_, _) => Task.FromResult(MainRange);
            form.Onto = form.OntoChoices[1];
            return Task.FromResult(true);
        };
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);
        Assert.Equal("Nothing was rebased: the starting point changed while the files were being saved. Check the plan and start again.", form.Status);
        Assert.Equal([Two, Four], form.Rows.Select(row => row.Commit));
    }

    [Fact]
    public async Task ARebaseWaitsForAGitOrPackageOperation()
    {
        var (form, runner, host) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        host.RebaseBlockedReason = "Wait for the package operation to finish.";
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);
        Assert.Equal("Wait for the package operation to finish.", form.Problem);

        // One that starts while the files are being saved is caught too.
        host.RebaseBlockedReason = null;
        host.Save = () =>
        {
            host.RebaseBlockedReason = "Wait for the Git operation to finish.";
            return Task.FromResult(true);
        };
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);
        Assert.Equal("Wait for the Git operation to finish.", form.Problem);

        host.RebaseBlockedReason = null;
        host.Save = null;
        await form.StartCommand.ExecuteAsync(null);
        Assert.NotNull(runner.Started);
    }

    [Fact]
    public async Task EveryCommandThatChangesTheRepositoryRunsAsTheGitPanesAction()
    {
        var (form, runner, host) = await OpenAsync();
        await form.OpenAsync();
        Assert.Empty(host.GitOperations);

        runner.Results.Enqueue(new(ConflictAt(Two), ""));
        runner.Results.Enqueue(new(ConflictAt(Three), ""));
        runner.Results.Enqueue(new(ConflictAt(Four), ""));
        form.Rows[3].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);
        await form.ContinueCommand.ExecuteAsync(null);
        await form.SkipCommand.ExecuteAsync(null);
        await form.AbortCommand.ExecuteAsync(null);
        form.Rows[3].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);
        await form.UndoCommand.ExecuteAsync(null);
        Assert.Equal(["Rebase", "Continue the rebase", "Skip a commit in the rebase", "Abort the rebase", "Rebase", "Undo the rebase"], host.GitOperations);
        Assert.Equal(["continue", "skip", "abort", "undo topic"], runner.Calls);
    }

    [Fact]
    public async Task WhileTheGitPaneRunsAnActionNothingRunsAndTheFormSaysWhy()
    {
        var (form, runner, host) = await OpenAsync();
        form.Rows[3].Action = A.Drop;
        host.GitBusy = true;
        await form.StartCommand.ExecuteAsync(null);
        Assert.Null(runner.Started);
        Assert.Equal("Wait for the Git operation to finish.", form.Problem);
        // Nothing ran, so the plan is kept as it was.
        Assert.Equal(A.Drop, form.Rows[3].Action);

        host.GitBusy = false;
        runner.Results.Enqueue(new(ConflictAt(Two), ""));
        await form.StartCommand.ExecuteAsync(null);
        Assert.True(form.IsStopped);
        host.GitBusy = true;
        await form.ContinueCommand.ExecuteAsync(null);
        await form.SkipCommand.ExecuteAsync(null);
        await form.AbortCommand.ExecuteAsync(null);
        Assert.Empty(runner.Calls);
        Assert.True(form.IsStopped);
        Assert.Equal("Wait for the Git operation to finish.", form.Error);
    }

    [Fact]
    public async Task ThroughTheGitPaneARefusalAndACancelStillReachTheForm()
    {
        var refusing = new RefusingRunner(new FakeRunner());
        var host = new FakeHost();
        var form = new RebasePlanViewModel(refusing, host);
        await form.OpenAsync();
        form.Rows[3].Action = A.Drop;
        await form.StartCommand.ExecuteAsync(null);
        Assert.Equal(["Rebase"], host.GitOperations);
        Assert.Equal("The branch has changed since the plan was made.", form.Error);

        var (cancelled, runner, cancelledHost) = await OpenAsync();
        var started = new TaskCompletionSource();
        runner.Start = async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new(null, "");
        };
        cancelled.Rows[3].Action = A.Drop;
        var run = cancelled.StartCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(cancelled.IsBusy);
        // The form's Cancel reaches the command the Git pane is running.
        cancelled.CancelCommand.Execute(null);
        await run;
        Assert.Equal(["Rebase"], cancelledHost.GitOperations);
        Assert.Equal("Cancelled. Git stopped where it was; the form shows whether the rebase is still waiting.", cancelled.Status);
        Assert.False(cancelled.IsBusy);
    }

    private sealed class RefusingRunner(FakeRunner inner) : IRebasePlanRunner
    {
        public Task<RebasePlanRepository> ReadRepositoryAsync(string path, CancellationToken cancellationToken = default) => inner.ReadRepositoryAsync(path, cancellationToken);
        public Task<RebasePlanRange> ReadRangeAsync(string root, RebasePlanOnto onto, int lastCount, CancellationToken cancellationToken = default) => inner.ReadRangeAsync(root, onto, lastCount, cancellationToken);

        public Task<RebasePlanRunResult> StartAsync(RebasePlanRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<RebasePlanRunResult>(new InvalidOperationException("The branch has changed since the plan was made."));

        public Task<RebasePlanRunResult> ContinueAsync(string root, CancellationToken cancellationToken = default) => inner.ContinueAsync(root, cancellationToken);
        public Task<RebasePlanRunResult> SkipAsync(string root, CancellationToken cancellationToken = default) => inner.SkipAsync(root, cancellationToken);
        public Task AbortAsync(string root, CancellationToken cancellationToken = default) => inner.AbortAsync(root, cancellationToken);
        public Task<string> UndoAsync(string root, string branch, CancellationToken cancellationToken = default) => inner.UndoAsync(root, branch, cancellationToken);
        public Task<RebasePlanStop?> ReadStopAsync(string root, CancellationToken cancellationToken = default) => inner.ReadStopAsync(root, cancellationToken);
    }
}
