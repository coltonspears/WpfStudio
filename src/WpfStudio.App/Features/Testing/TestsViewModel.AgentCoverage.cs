using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Testing;

/// <summary>Runs with coverage an agent asked for, through the same path as the pane's own "Run all tests with coverage". Called on the UI thread.</summary>
public sealed partial class TestsViewModel
{
    /// <summary>
    /// Runs the chosen tests with coverage, or every test for a single empty choice, and returns what the test projects wrote; null when
    /// nothing ran. Unlike the pane's commands it can be cancelled, since an agent's call can be.
    /// </summary>
    public async Task<CoverageCollection?> RunWithCoverageForAgentAsync(IReadOnlyList<StudioTestChoice> choices, CancellationToken cancel)
    {
        if (IsHostBusy || IsRunning) throw new InvalidOperationException("A build, test run or launch is going on. Wait for it to end, then try again.");
        var keys = choices.Select(choice => new TestKey(choice.ProjectPath, choice.ClassName, choice.Method)).ToArray();
        // The plan for every test is recognized by reference: it stands for the whole solution even when the tests are not known.
        IReadOnlyList<TestKey> chosen = keys.Length == 1 && keys[0] == new TestKey() ? Everything : keys;
        var collection = new CoverageCollection();
        _coverage = collection;
        try { await RunAsync(() => chosen, debug: false, cancel); }
        finally { if (ReferenceEquals(_coverage, collection)) _coverage = null; }
        return collection.Runs.Count == 0 ? null : collection;
    }
}
