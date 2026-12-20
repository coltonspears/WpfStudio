using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>How a repeated run went.</summary>
/// <param name="Ran">Tests ran: the build succeeded and there was something to run.</param>
/// <param name="Requested">The runs asked for.</param>
/// <param name="Runs">The runs that ended; one stopped part-way is not counted.</param>
/// <param name="FailedRun">The first run in which a test failed or the test process ended with an error, counted from 1; 0 when none did.</param>
/// <param name="Lines">Each test, or case of one, with how often it passed, the lowest pass rate first.</param>
/// <param name="Status">What the status bar says it found.</param>
public sealed record TestRepeatOutcome(bool Ran, int Requested, int Runs, int FailedRun, bool Cancelled, IReadOnlyList<TestRepeatLine> Lines, string Status)
{
    internal static TestRepeatOutcome NotRun(int requested) => new(false, requested, 0, 0, false, [], "");
}

/// <summary>
/// Running the same tests again and again after one build: Run until failure stops at the first run in which a test failed and leaves that
/// run's results in the list; the flaky check runs every time and then lists the tests that did not pass each time, with their pass rate.
/// Both use the run setup, as every run does, and say in the status bar which run is going on.
/// </summary>
public sealed partial class TestsViewModel
{
    public const int MaximumRepeat = 100;

    /// <summary>How many times Run until failure and the flaky check run the tests at most.</summary>
    public static IReadOnlyList<Choice<int>> RepeatCounts { get; } = [.. new[] { 5, 10, 25, 50, 100 }.Select(count => new Choice<int>(count, $"{count}×", $"Run them {count} times"))];

    [ObservableProperty]
    public partial int RepeatCount { get; set; } = 10;

    /// <summary>What the last flaky check found, over the tests until it is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaylistPanelShown))]
    public partial TestRepeatReportViewModel? RepeatReport { get; private set; }

    partial void OnIsHostBusyChanged(bool value)
    {
        RunUntilFailureCommand.NotifyCanExecuteChanged();
        CheckForFlakyTestsCommand.NotifyCanExecuteChanged();
    }

    // The run setup and these are shown in the same place, one at a time.
    partial void OnIsRunSetupOpenChanged(bool oldValue, bool newValue)
    {
        if (newValue)
        {
            RepeatReport = null;
            PlaylistForm = null;
        }
    }

    /// <summary>
    /// Runs <paramref name="row"/>'s tests until a run fails, at most <see cref="RepeatCount"/> times. Without a row, the playlist shown, or
    /// else the selected tests.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunUntilFailureAsync(TestNode? row) => RepeatRowAsync(row ?? (_playlist is null ? Selected : null), stopOnFailure: true);

    /// <summary>Runs <paramref name="row"/>'s tests <see cref="RepeatCount"/> times and lists those that did not pass every time.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CheckForFlakyTestsAsync(TestNode? row) => RepeatRowAsync(row ?? (_playlist is null ? Selected : null), stopOnFailure: false);

    private Task RepeatRowAsync(TestNode? row, bool stopOnFailure)
    {
        int count = Math.Clamp(RepeatCount, 1, MaximumRepeat);
        if (row is null)
        {
            if (_playlist is not { } playlist)
            {
                _host.ReportStatus("Select a test, a class or a project first, or choose a playlist");
                return Task.CompletedTask;
            }
            return RepeatAsync(PlaylistKeys, playlist.Name, stopOnFailure, count, default, report: true);
        }
        IReadOnlyList<TestKey> keys = row.Kind == TestNodeKind.Case ? [CaseKey(row)]
            // While a playlist is shown, a class or project stands for its tests that are in it.
            : _playlistKeys is not null && row.Kind != TestNodeKind.Method ? [.. Shown(row).Distinct().Select(KeyOf)]
            : KeysOf(row);
        var what = row.Kind == TestNodeKind.Case ? $"{row.Parent!.Name} {row.Name}" : row.Name;
        return RepeatAsync(() => keys, what, stopOnFailure, count, default, report: true);
    }

    /// <summary>One case, by the name its framework gives it, as Run this case runs it.</summary>
    private TestKey CaseKey(TestNode row)
    {
        var test = row.Parent!;
        var filter = row.Result is { } result ? TestFilter.ForCase(result, test.Results) : new(null, "This case has no result to name it by, so all cases of the test run");
        if (filter.Reason is { } reason) _host.ReportStatus(reason);
        return new(test.ProjectPath, test.Test.ClassName, test.Test.Method, CaseFilter: filter.Filter);
    }

    /// <param name="choose">Called once the list is up to date; null when nothing is to run and the person has been told why.</param>
    /// <param name="what">The tests, as the flaky check's report names them.</param>
    /// <param name="report">Show the flaky check's report over the tests.</param>
    private async Task<(TestRepeatOutcome Outcome, IReadOnlyList<TestTarget> Plan)> RepeatAsync(Func<IReadOnlyList<TestKey>?> choose, string what, bool stopOnFailure, int count,
        CancellationToken cancel, bool report)
    {
        await EnsureRunSetupAsync();
        IReadOnlyList<TestTarget> plan = [];
        TestRepeatOutcome? outcome = null;
        await _host.RunTestsAsync(async token =>
        {
            await ReadTestsAsync(token);
            if (choose() is not { } keys) return [];
            plan = Plan(keys);
            if (plan.Count == 0)
            {
                _host.ReportStatus("There is no test here");
                return [];
            }
            _last = keys;
            RunAgainCommand.NotifyCanExecuteChanged();
            RepeatReport = null;
            _messenger.Send(new ShowToolMessage(Workbenches.Tests));
            // Built once, as a run of the same tests is; each run after that is without a build.
            return plan.Count > 1 && plan.Count == _all.Count && _host.WorkspacePath is { } path && !path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)
                ? [path] : plan.Select(target => target.Path).ToArray();
        }, async (configuration, token) =>
        {
            outcome = await RepeatPlanAsync(plan, configuration, count, stopOnFailure, token);
            if (report && !stopOnFailure) ShowRepeatReport(outcome, what);
            return outcome.Status;
        }, cancel, RunSetup.Applied.Configuration);
        return (outcome ?? TestRepeatOutcome.NotRun(count), plan);
    }

    /// <summary>
    /// Runs the plan up to <paramref name="count"/> times, each target of it in turn, without building. A run that is stopped part-way is
    /// left out of the pass rates; the tests it got to keep what they did in the list.
    /// </summary>
    private async Task<TestRepeatOutcome> RepeatPlanAsync(IReadOnlyList<TestTarget> plan, string configuration, int count, bool stopOnFailure, CancellationToken token)
    {
        var chosen = plan.SelectMany(target => target.Tests).ToArray();
        var tally = new TestRepeatTally();
        bool cancelled = false;
        int failedRun = 0, failedInRun = 0, ranInRun = 0;
        string? problem = null;
        IsRunning = true;
        try
        {
            for (int run = 1; run <= count; run++)
            {
                if (token.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                foreach (var test in chosen) test.IsAwaited = true;
                Publish();
                var silent = new List<string>();
                var broken = new List<string>();
                bool completed = true;
                int failed = 0, ran = 0;
                foreach (var target in plan)
                {
                    var name = Path.GetFileNameWithoutExtension(target.Path);
                    _host.ReportStatus($"Run {run} of {count} · running the tests of {name}…");
                    TestRunResult result;
                    try
                    {
                        result = await RunTargetAsync(target, configuration, debug: false, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        completed = false;
                        break;
                    }
                    if (result.Cancelled)
                    {
                        completed = false;
                        break;
                    }
                    tally.Add(target.Path, result.Results);
                    ran += result.Results.Count;
                    failed += result.Results.Count(one => one.Outcome == TestOutcome.Failed);
                    if (!result.HasResults) silent.Add(name);
                    // Failed tests are a reason to end with an error. Without any, something else went wrong, such as a test that ended the whole process.
                    else if (result.ExitCode != 0 && result.Results.All(one => one.Outcome != TestOutcome.Failed)) broken.Add(name);
                }
                foreach (var test in chosen) test.IsAwaited = false;
                tally.EndRun(completed);
                if (!completed)
                {
                    cancelled = true;
                    break;
                }
                if (silent.Count > 0)
                {
                    problem = $"{string.Join(", ", silent)} ended without results in run {run}. Output says why.";
                    break;
                }
                if (broken.Count > 0) problem ??= $"{string.Join(", ", broken)} ended with an error in run {run}, so results can be missing. Output says why.";
                if (failed == 0 && broken.Count == 0) continue;
                if (failedRun == 0)
                {
                    failedRun = run;
                    failedInRun = failed;
                    ranInRun = ran;
                }
                if (stopOnFailure) break;
            }
        }
        finally
        {
            IsRunning = false;
            foreach (var test in chosen) test.IsAwaited = false;
            Publish();
            RefreshIfShown();
        }
        var lines = tally.Lines();
        string status;
        if (tally.Runs == 0 && cancelled) status = "Test run cancelled";
        else if (stopOnFailure)
            status = failedRun > 0 ? failedInRun > 0 ? $"Run {failedRun} of {count} failed: " + (ranInRun == 1 ? "the test failed" : $"{failedInRun:N0} of {ranInRun:N0} tests failed") + ". The list shows that run."
                    : $"Run {failedRun} of {count} failed: {problem}"
                : problem is not null ? problem
                : cancelled ? $"Stopped after {tally.Runs} of {count} runs, " + (tally.Runs == 1 ? "which passed" : "which all passed")
                : count == 1 ? "The one run passed" : $"All {count} runs passed";
        else
        {
            var notAlways = tally.NotAlwaysPassed();
            status = (notAlways.Count == 0 ? tally.Runs == 1 ? "Flaky check: every test passed in the one run" : $"Flaky check: every test passed in all {tally.Runs:N0} runs"
                    : $"Flaky check: {Plural(notAlways.Count, "test")} did not pass every time in {Plural(tally.Runs, "run")}")
                + (cancelled ? $", stopped after {tally.Runs} of {count}" : "") + (problem is null ? "" : ". " + problem);
        }
        return new(true, count, tally.Runs, failedRun, cancelled, lines, status);
    }

    /// <summary>Shows what a flaky check found over the tests, when a test did not pass every time.</summary>
    private void ShowRepeatReport(TestRepeatOutcome outcome, string what)
    {
        var lines = outcome.Lines.Where(line => !line.PassedEveryTime && line.Skipped < line.Runs).ToArray();
        if (outcome.Runs == 0 || lines.Length == 0) return;
        var title = $"Flaky check of {what}: {Plural(outcome.Runs, "run")}" + (outcome.Cancelled ? $", stopped before {outcome.Requested}" : "");
        var summary = $"{lines.Length:N0} of {Plural(outcome.Lines.Count, "test")} did not pass every time. Select one to see the first time it failed.";
        IsRunSetupOpen = false;
        PlaylistForm = null;
        RepeatReport = new(title, summary, lines, () => RepeatReport = null, line => OpenAsync(FindTest(line)));
    }

    private TestNode? FindTest(TestRepeatLine line) => _byName.TryGetValue(new(line.ClassName, line.Method), out var rows)
        ? rows.Find(row => row.ProjectPath.Equals(line.ProjectPath, StringComparison.OrdinalIgnoreCase)) ?? rows[0] : null;

    // ------------------------------------------------------------------ Agents

    /// <summary>
    /// Runs the chosen tests <paramref name="repeat"/> times after one build, as Run until failure does when <paramref name="stopOnFailure"/>
    /// and as the flaky check does otherwise, under the workspace gate, and returns once the runs ended.
    /// </summary>
    public async Task<(AgentRun Run, TestRepeatOutcome Repeat)> RunRepeatedForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, CancellationToken cancel)
    {
        var (outcome, plan) = await RepeatAsync(() =>
        {
            var keys = choices.Select(choice => new TestKey(choice.ProjectPath, choice.ClassName, choice.Method)).ToArray();
            IReadOnlyList<TestKey> chosen = !failedOnly ? keys
                : [.. _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0 && keys.Any(key => key.Covers(test))).Select(KeyOf)];
            // Every test, when the language service does not know them: the plan stands for the whole solution then.
            return chosen.Count == 1 && chosen[0] == new TestKey() ? Everything : chosen;
        }, "the tests an agent chose", stopOnFailure, Math.Clamp(repeat, 1, MaximumRepeat), cancel, report: false);
        var tests = plan.SelectMany(target => target.Tests).Distinct().Select(ForAgent).ToArray();
        if (outcome.Ran && tests.Length == 0) tests = [.. _all.SelectMany(project => project.Methods()).Where(test => test.Results.Count > 0).Select(ForAgent)];
        return (new(outcome.Ran, tests), outcome);
    }
}
