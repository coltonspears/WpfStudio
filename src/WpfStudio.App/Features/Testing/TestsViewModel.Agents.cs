using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>
/// The Tests pane as an agent uses it: the same list, and runs that go through the same path as the pane's own Run, so
/// that the user watches them there. Everything here is called on the UI thread.
/// </summary>
public sealed partial class TestsViewModel
{
    /// <summary>How a run an agent asked for went: whether any test was run, and the tests it chose.</summary>
    public sealed record AgentRun(bool Ran, IReadOnlyList<StudioTest> Tests);

    /// <summary>Every test of the solution with what it did when it last ran, whatever the pane's filter shows. Reads the list anew when sources changed.</summary>
    public async Task<IReadOnlyList<StudioTest>> TestsForAgentAsync(CancellationToken cancel)
    {
        if (_host.WorkspacePath is not null && _workspace.IsConnected && !IsRunning) await ReadTestsAsync(cancel);
        return [.. _all.SelectMany(project => project.Methods()).Select(ForAgent)];
    }

    /// <summary>
    /// Saves, builds and runs the chosen tests as the pane's Run does, under the workspace gate, and returns once the run ended.
    /// Ran is false when nothing ran: the build failed, the run was cancelled, or the workspace was busy.
    /// </summary>
    public async Task<AgentRun> RunForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, CancellationToken cancel)
    {
        bool ran = false;
        IReadOnlyList<TestTarget> plan = [];
        await EnsureRunSetupAsync();
        await _host.RunTestsAsync(async token =>
        {
            await ReadTestsAsync(token);
            var keys = choices.Select(choice => new TestKey(choice.ProjectPath, choice.ClassName, choice.Method)).ToArray();
            IReadOnlyList<TestKey> chosen = !failedOnly ? keys
                : [.. _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0 && keys.Any(key => key.Covers(test))).Select(KeyOf)];
            // Every test, when the language service does not know them: the plan stands for the whole solution then.
            plan = Plan(chosen.Count == 1 && chosen[0] == new TestKey() ? Everything : chosen);
            if (plan.Count == 0) { _host.ReportStatus("There is no test here"); return []; }
            _last = chosen;
            RunAgainCommand.NotifyCanExecuteChanged();
            _messenger.Send(new ShowToolMessage(Workbenches.Tests));
            return plan.Count > 1 && plan.Count == _all.Count && _host.WorkspacePath is { } path && !path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)
                ? [path] : plan.Select(target => target.Path).ToArray();
        }, (configuration, token) => { ran = true; return RunPlanAsync(plan, configuration, debug: false, token); }, cancel, RunSetup.Applied.Configuration);
        var tests = plan.SelectMany(target => target.Tests).Distinct().Select(ForAgent).ToArray();
        // A run of the whole solution without a known list has its results recorded as they came.
        if (ran && tests.Length == 0) tests = [.. _all.SelectMany(project => project.Methods()).Where(test => test.Results.Count > 0).Select(ForAgent)];
        return new(ran, tests);
    }

    private static StudioTest ForAgent(TestNode test) => new(test.ProjectPath, test.Test.ClassName, test.Test.Method, test.Entry?.Path, test.Entry?.Line, AgentOutcome(test.Outcome),
        [.. test.Results.Select(result => new StudioTestResult(result.Case, AgentOutcome(result.Outcome), result.Duration, result.Message, result.StackTrace, result.Output))]);

    private static StudioTestOutcome AgentOutcome(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Running => StudioTestOutcome.Running, TestOutcome.Passed => StudioTestOutcome.Passed, TestOutcome.Skipped => StudioTestOutcome.Skipped,
        TestOutcome.Failed => StudioTestOutcome.Failed, _ => StudioTestOutcome.NotRun,
    };
}
