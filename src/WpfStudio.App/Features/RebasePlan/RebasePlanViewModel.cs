using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Git.RebasePlan;

namespace WpfStudio.App.Features.RebasePlan;

/// <summary>What the rebase form needs from the shell.</summary>
public interface IRebasePlanHost
{
    /// <summary>The open solution or folder; its repository is the one the Git pane shows.</summary>
    string? RebasePlanWorkspacePath { get; }
    /// <summary>Saves open documents before Git rewrites files; false when the user cancelled.</summary>
    Task<bool> SaveBeforeRebaseAsync();
    /// <summary>Why no rebase may start now, such as a Git or package operation still running; null when it may.</summary>
    string? RebaseBlockedReason { get; }
    /// <summary>
    /// Runs a Git command that changes the repository as the Git pane's one running action, so none of the pane's own actions can run
    /// beside it, even with the form closed. False when the pane would not take it (another action is running), and then nothing ran.
    /// The action's exceptions, cancellation included, reach the caller; <paramref name="cancel"/> is the only thing that cancels it.
    /// </summary>
    Task<bool> RunAsGitOperationAsync(string label, Func<CancellationToken, Task> action, CancellationToken cancel);
    /// <summary>Git changed the branch and working files: refresh the Git pane, the editors' change margins and the project.</summary>
    void RebasePlanChangedRepository();
    /// <summary>Shows the conflicted files in the Git pane, where the conflict resolver is.</summary>
    void ShowRebaseConflicts();
    /// <summary>Puts the outcome in the status bar too, so it is seen after the form closes.</summary>
    void ReportRebaseStatus(string text);
}

/// <summary>
/// Tools > Rebase commits…: plan an interactive rebase with dropdowns and buttons, see the branch it leaves before anything is
/// rewritten, run it, and handle a stop (resolve, continue, skip, abort) or undo it afterwards. Git work goes through
/// <see cref="IRebasePlanRunner"/>; nothing here pushes.
/// </summary>
public sealed partial class RebasePlanViewModel(IRebasePlanRunner runner, IRebasePlanHost host) : ObservableObject
{
    private RebasePlanRange? _range;
    private CancellationTokenSource? _load;
    private CancellationTokenSource? _operation;
    private int _loadVersion;
    /// <summary>A read for a new starting point is running: the rows on screen belong to the old one, so Start stays off.</summary>
    private bool _loadingRange;
    private bool _quiet;
    /// <summary>The branch the last rebase finished on here, which Undo puts back; cleared when the form opens on another branch.</summary>
    private string? _finishedBranch;
    /// <summary>The preview of the plan that is running, to report its counts when it finishes after a stop.</summary>
    private RebasePlanPreview? _running;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ContinueCommand), nameof(SkipCommand), nameof(AbortCommand), nameof(UndoCommand), nameof(ResetPlanCommand), nameof(SquashAllFixupsCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string BusyText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    /// <summary>The outcome of the last run, undo or abort.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(CanPlan))]
    public partial RebasePlanRepository? Repository { get; private set; }

    public ObservableCollection<RebasePlanOnto> OntoChoices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLastCount))]
    public partial RebasePlanOnto? Onto { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<int> LastCountChoices { get; private set; } = [];

    [ObservableProperty]
    public partial int LastCount { get; set; } = 5;

    public bool ShowsLastCount => Onto?.IsLastCommits == true;

    public ObservableCollection<RebasePlanRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial RebasePlanRowViewModel? SelectedRow { get; set; }

    public ObservableCollection<RebasePlanResultCommit> Result { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial RebasePlanPreview? Preview { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>Why Start is disabled, shown beside it.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsDirty { get; private set; }

    /// <summary>Stash my changes first and restore them after; on by default when the working tree has changes.</summary>
    [ObservableProperty]
    public partial bool Autostash { get; set; }

    /// <summary>The rebase Git is waiting in; the form shows it instead of the plan.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopped), nameof(CanPlan), nameof(IsConflict))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ContinueCommand), nameof(SkipCommand), nameof(AbortCommand), nameof(ResolveConflictsCommand))]
    public partial RebasePlanStop? Stop { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    public partial bool CanUndo { get; private set; }

    public bool HasError => Error.Length > 0;
    public bool IsStopped => Stop is not null;
    public bool IsConflict => Stop?.Kind == RebasePlanStopKind.Conflict;
    /// <summary>The planning form shows: a branch is checked out and no rebase is waiting.</summary>
    public bool CanPlan => Stop is null && Repository is { Branch: not null, HeadId: not null };
    public string Title => Repository?.Branch is { } branch ? $"Rebase {branch}" : "Rebase commits";

    partial void OnOntoChanged(RebasePlanOnto? value)
    {
        if (!_quiet) LoadRange();
    }

    partial void OnLastCountChanged(int value)
    {
        if (!_quiet && Onto?.IsLastCommits == true) LoadRange();
    }

    partial void OnAutostashChanged(bool value)
    {
        if (!_quiet) Recompute();
    }

    /// <summary>Opens the form on the workspace's repository: the waiting rebase if there is one, else a new plan.</summary>
    public async Task OpenAsync()
    {
        IsOpen = true;
        // A run that is still going keeps its state; the form shows it working.
        if (IsBusy) return;
        Error = "";
        await ReloadAsync(keepStatus: false);
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _load?.Cancel();
    }

    /// <summary>Cancels the git command that is running. A rebase cut short is reported as it stands: untouched, or waiting.</summary>
    [RelayCommand]
    private void Cancel() => _operation?.Cancel();

    private async Task ReloadAsync(bool keepStatus)
    {
        if (!keepStatus) Status = "";
        if (host.RebasePlanWorkspacePath is not { } path)
        {
            Clear();
            Error = "Open a solution or folder in a Git repository first.";
            return;
        }
        RebasePlanRepository repository;
        try
        {
            repository = await RunAsync("Reading the repository…", token => runner.ReadRepositoryAsync(path, token));
        }
        catch (Exception ex) when (IsGitFailure(ex))
        {
            Clear();
            Error = Explain(ex);
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (_finishedBranch is not null && (repository.Branch != _finishedBranch || repository.BackupId is null)) _finishedBranch = null;
        CanUndo = _finishedBranch is not null && repository.InProgress is null;
        Repository = repository;
        Stop = repository.InProgress;
        IsDirty = repository.IsDirty;
        _quiet = true;
        Autostash = repository.IsDirty;
        _quiet = false;
        if (Stop is not null) return;
        if (repository.Branch is null)
        {
            Clear();
            Error = "HEAD is detached. Switch to a branch first, then plan its rebase.";
            return;
        }
        if (repository.HeadId is null)
        {
            Clear();
            Error = "The branch has no commits yet.";
            return;
        }
        var choices = repository.OntoChoices;
        _quiet = true;
        try
        {
            OntoChoices.Clear();
            foreach (var choice in choices) OntoChoices.Add(choice);
            LastCountChoices = [.. Enumerable.Range(1, Math.Max(1, repository.CommitCount))];
            LastCount = Math.Clamp(LastCount, 1, Math.Max(1, repository.CommitCount));
            Onto = choices.FirstOrDefault(choice => choice == Onto) ?? repository.DefaultOnto;
        }
        finally
        {
            _quiet = false;
        }
        await LoadRangeAsync();
    }

    private void Clear()
    {
        Repository = null;
        Stop = null;
        _range = null;
        // A read still running is for the repository that is gone.
        _loadVersion++;
        _loadingRange = false;
        Rows.Clear();
        OntoChoices.Clear();
        Recompute();
    }

    private void LoadRange() => LoadRangeAsync().Forget();

    /// <summary>Reads the commits for the chosen starting point; a newer choice supersedes a read still running.</summary>
    private async Task LoadRangeAsync()
    {
        if (Repository is not { } repository || Onto is not { } onto) return;
        _load?.Cancel();
        var load = _load = new CancellationTokenSource();
        var version = ++_loadVersion;
        Error = "";
        // Until this read is back the plan on screen is for the previous choice: nothing may start from it.
        _range = null;
        _loadingRange = true;
        Recompute();
        try
        {
            var range = await runner.ReadRangeAsync(repository.Root, onto, LastCount, load.Token);
            if (version != _loadVersion) return;
            _loadingRange = false;
            _range = range;
            SelectedRow = null;
            Rows.Clear();
            foreach (var commit in range.Commits)
                Rows.Add(new(commit, commit.IsOnTarget ? RebasePlanAction.Drop : RebasePlanAction.Pick, Recompute));
            if (range.IsTruncated) Error = $"Only the newest {RebasePlanRules.MaxCommits} commits are listed. Rebase a range this long from the command line.";
        }
        catch (OperationCanceledException)
        {
            if (version == _loadVersion)
            {
                _loadingRange = false;
                Recompute();
            }
            return;
        }
        catch (Exception ex) when (IsGitFailure(ex))
        {
            if (version != _loadVersion) return;
            _loadingRange = false;
            _range = null;
            Rows.Clear();
            Error = Explain(ex);
        }
        Recompute();
    }

    /// <summary>The plan as the rows describe it, with each message editor filled by the group it starts.</summary>
    public IReadOnlyList<RebasePlanStep> Steps()
    {
        var (bare, groups) = Grouped();
        return [.. Rows.Select((row, index) => new RebasePlanStep(row.Commit, row.Action,
            groups.TryGetValue(bare[index], out var group) && group.EditsMessage ? row.Message : null))];
    }

    /// <summary>The rows as steps without messages, and the group each head row starts: computed once per change, not once per row.</summary>
    private (List<RebasePlanStep> Bare, Dictionary<RebasePlanStep, RebasePlanGroup> Groups) Grouped()
    {
        var bare = Rows.Select(row => new RebasePlanStep(row.Commit, row.Action)).ToList();
        return (bare, RebasePlanRules.Groups(bare).ToDictionary<RebasePlanGroup, RebasePlanStep>(group => group.Head, ReferenceEqualityComparer.Instance));
    }

    private void Recompute()
    {
        var (bare, groups) = Grouped();
        string? joinProblem = null;
        for (var index = 0; index < Rows.Count; index++)
        {
            var group = groups.GetValueOrDefault(bare[index]);
            var shows = group?.EditsMessage == true;
            var label = group?.HasSquash == true ? "Message of the combined commit" : "New message";
            // Squash and fix-up need a kept commit before them; the reason is the same for every row until the first one kept.
            joinProblem = index == 0 || joinProblem is not null && !bare[index - 1].IsKept ? RebasePlanRules.JoinProblem(bare, index) : null;
            Rows[index].Apply(shows, label, group?.DefaultMessage ?? "", joinProblem, index > 0, index < Rows.Count - 1);
        }
        var preview = _range is null ? null : RebasePlanRules.Preview(Steps(), new(_range.Commits, _range.BaseUnchanged, IsDirty, Autostash));
        if (_range?.IsTruncated == true && preview is not null) preview = preview with { Problems = [Error, .. preview.Problems] };
        Preview = preview;
        Result.Clear();
        Warnings.Clear();
        foreach (var commit in preview?.Commits ?? []) Result.Add(commit);
        foreach (var warning in preview?.Warnings ?? []) Warnings.Add(warning);
        Summary = preview?.Summary ?? "";
        Problem = _loadingRange ? "Reading the commits for this starting point…" : preview?.Problem;
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        ResetPlanCommand.NotifyCanExecuteChanged();
        SquashAllFixupsCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ Editing the plan

    private bool CanEdit() => !IsBusy && Stop is null && Rows.Count > 0;
    private bool CanMoveUp(RebasePlanRowViewModel? row) => CanEdit() && (row ?? SelectedRow) is { } target && Rows.IndexOf(target) > 0;
    private bool CanMoveDown(RebasePlanRowViewModel? row) => CanEdit() && (row ?? SelectedRow) is { } target && Rows.IndexOf(target) is >= 0 and var index && index < Rows.Count - 1;

    /// <summary>Moves a row (the selected one when none is given, as Alt+Up does) one place earlier.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp(RebasePlanRowViewModel? row) => Move(row ?? SelectedRow, -1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown(RebasePlanRowViewModel? row) => Move(row ?? SelectedRow, 1);

    private void Move(RebasePlanRowViewModel? row, int delta)
    {
        if (row is null || !CanEdit()) return;
        var index = Rows.IndexOf(row);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Rows.Count) return;
        Rows.Move(index, target);
        SelectedRow = row;
        Recompute();
    }

    /// <summary>The order Git listed, every commit picked again (those already on the target dropped again), and Git's messages.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ResetPlan()
    {
        if (_range is null) return;
        var rows = Rows.ToDictionary(row => row.Commit.Id, StringComparer.Ordinal);
        Rows.Clear();
        foreach (var commit in _range.Commits)
        {
            var row = rows[commit.Id];
            row.Reset(commit.IsOnTarget ? RebasePlanAction.Drop : RebasePlanAction.Pick);
            Rows.Add(row);
        }
        Recompute();
    }

    /// <summary>Moves every fixup! and squash! commit under the commit it names and sets its action, as --autosquash would.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void SquashAllFixups()
    {
        var steps = Steps();
        var ordered = RebasePlanRules.AutoSquash(steps);
        var rows = Rows.ToDictionary(row => row.Commit.Id, StringComparer.Ordinal);
        var moved = ordered.Count(step => RebasePlanRules.AutoSquashTarget(step.Commit.Subject) is not null && step.Action != rows[step.Commit.Id].Action);
        Rows.Clear();
        foreach (var step in ordered)
        {
            var row = rows[step.Commit.Id];
            row.SetActionQuietly(step.Action);
            Rows.Add(row);
        }
        Status = moved == 0 ? "No fix-up commit has an earlier commit to go with." : moved == 1 ? "1 fix-up moved under its commit." : $"{moved} fix-ups moved under their commits.";
        Recompute();
    }

    // ------------------------------------------------------------------ Running

    private bool CanStart() => !IsBusy && Stop is null && _range is not null && Repository?.Branch is not null && Preview?.CanStart == true;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (Repository is not { Branch: { } branch } repository || _range is not { } range || Preview is not { CanStart: true } preview) return;
        if (host.RebaseBlockedReason is { } blocked)
        {
            Problem = blocked;
            return;
        }
        // The plan is taken as it is when Start is pressed; saving can wait on the user, and the form can change meanwhile.
        var request = new RebasePlanRequest(repository.Root, branch, range, Steps(), Autostash && IsDirty);
        var version = _loadVersion;
        if (!await SaveAsync())
        {
            Status = "Nothing was rebased: the open files were not saved.";
            return;
        }
        if (version != _loadVersion || !ReferenceEquals(range, _range) || !ReferenceEquals(repository, Repository))
        {
            Status = "Nothing was rebased: the starting point changed while the files were being saved. Check the plan and start again.";
            return;
        }
        if (host.RebaseBlockedReason is { } nowBlocked)
        {
            Problem = nowBlocked;
            return;
        }
        _running = preview;
        await OperateAsync("Rebasing…", "Rebase", token => runner.StartAsync(request, token), branch);
    }

    private bool CanResume() => !IsBusy && Stop is not null;

    [RelayCommand(CanExecute = nameof(CanResume))]
    private Task ContinueAsync() => Repository is { } repository
        ? OperateAsync("Continuing…", "Continue the rebase", token => runner.ContinueAsync(repository.Root, token), Stop?.Progress.Branch)
        : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanResume))]
    private Task SkipAsync() => Repository is { } repository
        ? OperateAsync("Skipping the commit…", "Skip a commit in the rebase", token => runner.SkipAsync(repository.Root, token), Stop?.Progress.Branch)
        : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanResume))]
    private async Task AbortAsync()
    {
        if (Repository is not { } repository) return;
        var branch = Stop?.Progress.Branch;
        string? failure = null;
        try
        {
            await RunAsync("Aborting…", async token =>
            {
                await runner.AbortAsync(repository.Root, token);
                return true;
            }, "Abort the rebase");
            _running = null;
            Report(branch is null ? "The rebase was aborted; the branch is back where it was." : $"The rebase was aborted; {branch} is back where it was.");
        }
        catch (GitBusyException)
        {
            Error = GitBusyText;
            return;
        }
        catch (Exception ex) when (IsGitFailure(ex))
        {
            failure = Explain(ex);
        }
        catch (OperationCanceledException)
        {
            failure = "Aborting was cancelled. The form shows where the rebase stands.";
        }
        host.RebasePlanChangedRepository();
        await ReloadAsync(keepStatus: true);
        if (failure is not null) Error = failure;
    }

    /// <summary>Hides the form and shows the conflicted files in the Git pane; opening the form again comes back to this stop.</summary>
    [RelayCommand(CanExecute = nameof(IsConflictAndIdle))]
    private void ResolveConflicts()
    {
        IsOpen = false;
        host.ShowRebaseConflicts();
    }

    private bool IsConflictAndIdle() => !IsBusy && IsConflict;

    private bool CanUndoNow() => !IsBusy && CanUndo && _finishedBranch is not null;

    /// <summary>Puts the branch back on the commit recorded before the last rebase run here.</summary>
    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private async Task UndoAsync()
    {
        if (Repository is not { } repository || _finishedBranch is not { } branch) return;
        if (!await SaveAsync()) return;
        try
        {
            var id = await RunAsync("Undoing the rebase…", token => runner.UndoAsync(repository.Root, branch, token), "Undo the rebase");
            _finishedBranch = null;
            CanUndo = false;
            Report($"The rebase was undone: {branch} is back at {(id.Length > 7 ? id[..7] : id)}.");
        }
        catch (Exception ex) when (IsGitFailure(ex))
        {
            Error = Explain(ex);
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        host.RebasePlanChangedRepository();
        await ReloadAsync(keepStatus: true);
    }

    private async Task OperateAsync(string busyText, string gitLabel, Func<CancellationToken, Task<RebasePlanRunResult>> operation, string? branch)
    {
        Error = "";
        RebasePlanRunResult result;
        try
        {
            result = await RunAsync(busyText, operation, gitLabel);
        }
        catch (GitBusyException)
        {
            // Nothing ran, so the plan on screen stays as the user left it: no reload. Beside Start when planning, else on top.
            if (Stop is null) Problem = GitBusyText;
            else Error = GitBusyText;
            return;
        }
        catch (Exception ex) when (IsGitFailure(ex))
        {
            // Reloading shows where things stand; the refusal is shown after it, since reading the plan clears old errors.
            var message = Explain(ex);
            await ReloadAsync(keepStatus: true);
            Error = message;
            return;
        }
        catch (OperationCanceledException)
        {
            Report("Cancelled. Git stopped where it was; the form shows whether the rebase is still waiting.");
            host.RebasePlanChangedRepository();
            await ReloadAsync(keepStatus: true);
            return;
        }
        host.RebasePlanChangedRepository();
        if (result.Stop is { } stop)
        {
            Stop = stop;
            Status = "";
            return;
        }
        var preview = _running;
        _running = null;
        if (branch is not null) _finishedBranch = branch;
        var text = preview is null
            ? $"The rebase of {branch ?? "the branch"} finished."
            : $"Rebased {branch}: {(preview.Rewritten == 1 ? "1 commit" : $"{preview.Rewritten} commits")} rewritten{(preview.Dropped > 0 ? $", {preview.Dropped} dropped" : "")}.";
        if (preview?.NeedsForcePush == true) text += " Pushed commits were rewritten, so the next push must be forced (git push --force-with-lease). Nothing was pushed.";
        if (result.AutostashConflicted) text += " Your stashed changes did not apply cleanly to the result, so Git kept them in the stash.";
        Report(text);
        await ReloadAsync(keepStatus: true);
    }

    /// <summary>Saves the open documents first, as every Git action that rewrites files does; a refusal (a build is running) is shown.</summary>
    private async Task<bool> SaveAsync()
    {
        try
        {
            return await host.SaveBeforeRebaseAsync();
        }
        catch (InvalidOperationException ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    /// <summary>What Git or the file system can fail with; anything else is a bug and reaches the shell's fault report.</summary>
    private static bool IsGitFailure(Exception ex) => ex is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException;

    private static string Explain(Exception ex) =>
        ex is Win32Exception ? "Git was not found. Install Git for Windows, then open the form again." : ex.Message;

    private void Report(string text)
    {
        Status = text;
        host.ReportRebaseStatus(text);
    }

    /// <summary>The refusal when the Git pane is running an action of its own; the same words as the shell's reason before saving.</summary>
    public const string GitBusyText = "Wait for the Git operation to finish.";

    /// <summary>The Git pane would not take the command, so nothing ran: the plan and the repository are as they were.</summary>
    private sealed class GitBusyException() : InvalidOperationException(GitBusyText);

    /// <summary>
    /// Runs one runner call with the form busy and cancellable. A call that changes the repository names <paramref name="gitLabel"/> and
    /// runs as the Git pane's action, so the pane's own actions wait for it; when the pane is busy nothing runs and the call fails.
    /// </summary>
    private async Task<T> RunAsync<T>(string busyText, Func<CancellationToken, Task<T>> operation, string? gitLabel = null)
    {
        using var cancel = new CancellationTokenSource();
        _operation = cancel;
        BusyText = busyText;
        IsBusy = true;
        try
        {
            if (gitLabel is null) return await operation(cancel.Token);
            T result = default!;
            if (!await host.RunAsGitOperationAsync(gitLabel, async token => result = await operation(token), cancel.Token))
                throw new GitBusyException();
            return result;
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
            if (ReferenceEquals(_operation, cancel)) _operation = null;
        }
    }
}
