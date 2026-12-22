using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The cache of per-file XAML analyses that "check every project's XAML" answers from. A scan asks for up to 512 files, as many as the
/// cache holds, so which entry a new one evicts decides whether the next scan finds anything.
/// </summary>
public sealed class PerfPassXamlBatchCacheTests
{
    private static readonly ProjectId Project = ProjectId.CreateNewId();

    private static WorkspaceEngine.BatchCacheKey Key(int file, string version = "1") => new(Project, $"/views/View{file}.xaml", "hash" + file, version);

    private static WorkspaceEngine.BatchAnalysis Analysis(int file) => new([], true, "file " + file);

    /// <summary>Asks for every file in order, as a scan does, analyzing (adding) the ones that are not there; returns how many were analyzed.</summary>
    private static int Scan(WorkspaceEngine.XamlBatchCache cache, object gate, int files, Func<int, string> version)
    {
        int analyzed = 0;
        lock (gate)
            for (int file = 0; file < files; file++)
            {
                var key = Key(file, version(file));
                if (cache.Find(key) is { } found)
                {
                    Assert.Equal("file " + file, found.Status);
                    continue;
                }
                analyzed++;
                cache.Add(key, Analysis(file));
            }
        return analyzed;
    }

    [Fact]
    public void AFullScanAfterOneProjectChangedAnalyzesOnlyThatProjectAgain()
    {
        var gate = new object();
        var cache = new WorkspaceEngine.XamlBatchCache(gate);
        int files = WorkspaceEngine.XamlBatchCache.Capacity;
        Assert.Equal(files, Scan(cache, gate, files, _ => "1"));
        Assert.Equal(0, Scan(cache, gate, files, _ => "1"));
        // Files 100 to 125 belong to a project whose resources changed: their keys are new.
        Assert.Equal(26, Scan(cache, gate, files, file => file is >= 100 and < 126 ? "2" : "1"));
        // Back to the first state, then the second again: only those 26 files each time. Evicting the oldest entry analyzed all 512.
        Assert.Equal(26, Scan(cache, gate, files, _ => "1"));
        Assert.Equal(26, Scan(cache, gate, files, file => file is >= 100 and < 126 ? "2" : "1"));
        lock (gate) Assert.Equal(files, cache.Count);
    }

    [Fact]
    public void TheEntryUsedLeastRecentlyIsEvictedAndAReplacedEntryHoldsTheNewAnalysis()
    {
        var gate = new object();
        var cache = new WorkspaceEngine.XamlBatchCache(gate);
        lock (gate)
        {
            for (int file = 0; file < WorkspaceEngine.XamlBatchCache.Capacity; file++) cache.Add(Key(file), Analysis(file));
            Assert.NotNull(cache.Find(Key(0)));
            cache.Add(Key(1), new([], false, "replaced"));
            cache.Add(Key(9999), Analysis(9999));
            // File 2 was used least recently: files 0 and 1 were used after it.
            Assert.Null(cache.Find(Key(2)));
            Assert.Equal("file 0", cache.Find(Key(0))!.Status);
            Assert.Equal("replaced", cache.Find(Key(1))!.Status);
            Assert.NotNull(cache.Find(Key(9999)));
            Assert.Equal(WorkspaceEngine.XamlBatchCache.Capacity, cache.Count);
            cache.Clear();
            Assert.Equal(0, cache.Count);
            Assert.Null(cache.Find(Key(0)));
        }
    }

    [Fact]
    public void DiagnosticsBeyondTheBudgetEvictTheLeastRecentlyUsedEntries()
    {
        var gate = new object();
        var cache = new WorkspaceEngine.XamlBatchCache(gate);
        static WorkspaceEngine.BatchAnalysis WithDiagnostics(int count) =>
            new([.. Enumerable.Range(0, count).Select(i => new Contracts.WorkspaceDiagnostic("X", "m", "Error", null, 1, 1, i, 1))], true, null);
        lock (gate)
        {
            cache.Add(Key(0), WithDiagnostics(4000));
            cache.Add(Key(1), WithDiagnostics(4000));
            Assert.NotNull(cache.Find(Key(0)));
            // 8,192 diagnostics at most: file 1, used least recently, makes room.
            cache.Add(Key(2), WithDiagnostics(1000));
            Assert.Null(cache.Find(Key(1)));
            Assert.NotNull(cache.Find(Key(0)));
            Assert.NotNull(cache.Find(Key(2)));
        }
    }
}
