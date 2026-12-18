using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Testing;

/// <summary>
/// Run affected tests and the traits of the Tests pane, as the MCP tools read them: the same changes and the same language service
/// question as the pane's own command, without running anything and without touching what the pane shows. Called on the UI thread.
/// </summary>
public sealed partial class TestsViewModel
{
    /// <summary>
    /// The tests the changes since <paramref name="baseline"/> can affect, or since the pane's chosen baseline when it is null. The files in
    /// <paramref name="unsaved"/> (open with edits not on disk) count as changed too, since the language service already sees their text.
    /// </summary>
    public async Task<StudioAffectedTests> AffectedForAgentAsync(StudioAffectedBaseline? baseline, IReadOnlyList<string> unsaved, CancellationToken cancel)
    {
        var chosen = baseline ?? (Baseline == AffectedTestsBaseline.LastCommit ? StudioAffectedBaseline.LastCommit : StudioAffectedBaseline.LastTestRun);
        if (!_workspace.IsConnected)
            throw new InvalidOperationException("The language service is not running, so the affected tests are not known. It starts once the solution has loaded: try again in a moment, or run all tests with tests_run.");
        // Editors pass their text to the language service after a pause in typing; hand it over now, so that a test or a use typed a moment
        // ago is part of the answer, as the pane's own run has it through ReadTestsAsync.
        await _host.SyncEditorsAsync(cancel);
        var paths = new HashSet<string>(unsaved, StringComparer.OrdinalIgnoreCase);
        if (chosen == StudioAffectedBaseline.LastTestRun) paths.UnionWith(_changes.Keys);
        // As the pane does: until a run has tested the changes in this session, Git's changes stand in for the saves before it.
        bool fromGit = chosen == StudioAffectedBaseline.LastCommit || !_hasTestedChanges;
        var committed = fromGit && _host is IAffectedTestsHost host ? await host.GetChangesSinceCommitAsync(cancel) : null;
        if (committed is not null) paths.UnionWith(committed);
        if (paths.Count == 0)
            return new(chosen, [], [], 0, true, chosen == StudioAffectedBaseline.LastCommit
                ? committed is null ? "There is no last commit to compare with: the workspace is not in a Git repository, or Git is not installed. Ask with since set to last_test_run."
                    : "Nothing changed since the last commit, so no test is affected."
                : _hasTestedChanges ? "Nothing changed since the tests last ran, so no test is affected."
                : "No change is known yet. Run all tests once; from then on the files saved since are the changes.");
        var result = await _workspace.GetAffectedTestsAsync(new([.. paths]), cancel);
        string? status = result.Status ?? (result.ChangedFiles == 0 ? $"None of the {paths.Count:N0} changed files belongs to a loaded project." : null);
        return new(chosen, [.. result.Tests.Select(test => new StudioTestChoice(test.ProjectPath, test.ClassName, test.Method))], [.. paths], result.Projects, result.IsNarrowed, status);
    }

    /// <summary>The traits of every test the pane knows, as it shows them ("Category: Slow"), by <see cref="TraitKey"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TraitsForAgent()
    {
        var traits = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var test in _all.SelectMany(project => project.Methods()))
            if (test.Entry?.Traits is { Count: > 0 } found) traits[TraitKey(test.ProjectPath, test.Test.ClassName, test.Test.Method)] = [.. found.Select(trait => trait.ToString()).Distinct(StringComparer.Ordinal)];
        return traits;
    }

    public static string TraitKey(string projectPath, string className, string method) => projectPath + "\n" + className + "\n" + method;
}
