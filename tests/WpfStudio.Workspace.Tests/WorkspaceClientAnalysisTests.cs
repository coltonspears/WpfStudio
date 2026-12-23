using WpfStudio.Contracts;
using HeldWorker = WpfStudio.Workspace.Tests.WorkspaceClientNotificationTests.HeldWorker;

namespace WpfStudio.Workspace.Tests;

/// <summary>What may happen while a tab waits for its diagnostics, against a stand-in worker that holds the analysis for as long as a test needs.</summary>
public sealed class WorkspaceClientAnalysisTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly string Slow = Path.GetFullPath("Slow.cs");
    private static readonly string Other = Path.GetFullPath("Other.cs");
    private static readonly WorkspaceDiagnostic Finding = new("TST001", "Found.", "Warning", Slow, 1, 1, 0, 1);

    [Fact]
    public async Task OtherTabsAreUpdatedAnalyzedAndClosedWhileOneTabIsAnalyzed()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        var received = new List<string>();
        client.DiagnosticsReceived += (_, result) => received.Add(result.Path);

        var held = worker.HoldAnalysis();
        var slow = client.UpdateDocumentAsync(new(Slow, "class Slow { }", 1));
        await held.Received.WaitAsync(Limit);

        await client.UpdateDocumentAsync(new(Other, "class Other { }", 1, Analyze: false)).WaitAsync(Limit);
        Assert.True((await client.UpdateDocumentAsync(new(Other, "class Other { int _value; }", 2)).WaitAsync(Limit)).Accepted);
        await client.CloseDocumentAsync(Other).WaitAsync(Limit);
        Assert.False(slow.IsCompleted);
        Assert.Equal([Other], received);

        held.Answer(new(true, 1, [Finding]));
        var result = await slow.WaitAsync(Limit);
        Assert.Equal((true, 1L, Finding), (result.Accepted, result.Version, Assert.Single(result.Diagnostics)));
        Assert.Equal([Other, Slow], received);
    }

    [Fact]
    public async Task TheTextIsSentOnceAndAnAnalysisThatWasNotAcceptedIsNotAnnounced()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        int received = 0;
        client.DiagnosticsReceived += (_, _) => received++;

        var held = worker.HoldAnalysis();
        var slow = client.UpdateDocumentAsync(new(Slow, "class Slow { }", 1));
        await held.Received.WaitAsync(Limit);
        // What the worker answers for a file that was closed meanwhile. Sending the text again would open it there once more.
        held.Answer(new(false, 0, []));
        Assert.False((await slow.WaitAsync(Limit)).Accepted);
        Assert.Equal(0, received);
        Assert.Equal([new UpdateDocumentRequest(Slow, "class Slow { }", 1, Analyze: false)], worker.Updates);
    }

    [Fact]
    public async Task ClosingTheSolutionDoesNotWaitForAnAnalysisWhichIsThenCancelledAndNotReportedAsAFailure()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        var held = worker.HoldAnalysis();
        var slow = client.UpdateDocumentAsync(new(Slow, "class Slow { }", 1));
        await held.Received.WaitAsync(Limit);

        await client.UnloadAsync().WaitAsync(Limit);
        held.Fail(new IOException("The connection to the worker was lost."));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.WaitAsync(Limit));
    }

    [Fact]
    public async Task AFailureInAWorkerThatStillRunsIsReported()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        var held = worker.HoldAnalysis();
        var slow = client.UpdateDocumentAsync(new(Slow, "class Slow { }", 1));
        await held.Received.WaitAsync(Limit);
        held.Fail(new IOException("An analyzer could not be read."));
        await Assert.ThrowsAsync<IOException>(() => slow.WaitAsync(Limit));
    }

    [Fact]
    public async Task ARefreshedProjectModelDoesNotWaitForAnAnalysisWhichIsThenMadeAgain()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        var first = worker.HoldAnalysis();
        var slow = client.UpdateDocumentAsync(new(Slow, "class Slow { }", 1));
        await first.Received.WaitAsync(Limit);

        await client.RefreshAsync(new("Solution.sln")).WaitAsync(Limit);
        var second = worker.HoldAnalysis();
        first.Answer(new(false, 0, []));
        await second.Received.WaitAsync(Limit);
        second.Answer(new(true, 1, [Finding]));
        Assert.Equal(Finding, Assert.Single((await slow.WaitAsync(Limit)).Diagnostics));
    }
}
