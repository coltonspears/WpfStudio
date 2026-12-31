using WpfStudio.App.Services;

namespace WpfStudio.Shell.Tests;

public sealed class BurstBatcherTests
{
    [Fact]
    public void TheFirstItemGoesAtOnceAndWhatFollowsBeforeItIsTakenGoesWithIt()
    {
        var posted = new Queue<Action>();
        var batches = new List<IReadOnlyList<string>>();
        var batcher = new BurstBatcher<string>(posted.Enqueue, batches.Add, TimeSpan.FromMinutes(1));

        batcher.Add("b");
        for (int count = 0; count < 1000; count++) batcher.Add("a");
        batcher.Add("b");

        Assert.Single(posted);
        posted.Dequeue()();
        Assert.Equal(["b", "a"], Assert.Single(batches));
    }

    [Fact]
    public void ItemsRightAfterABatchWaitForTheNextOne()
    {
        var posted = new Queue<Action>();
        var batches = new List<IReadOnlyList<string>>();
        var batcher = new BurstBatcher<string>(posted.Enqueue, batches.Add, TimeSpan.FromMinutes(1));

        batcher.Add("first");
        posted.Dequeue()();
        batcher.Add("second");
        batcher.Add("third");

        Assert.Empty(posted);
        Assert.Single(batches);
    }

    [Fact]
    public async Task NothingIsLostWhenManyThreadsReportAtOnce()
    {
        var seen = new HashSet<int>();
        int calls = 0;
        var batcher = new BurstBatcher<int>(action => action(), batch =>
        {
            lock (seen)
            {
                calls++;
                seen.UnionWith(batch);
            }
        }, TimeSpan.FromMilliseconds(20));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
        {
            for (int item = 0; item < 5000; item++) batcher.Add(thread * 5000 + item);
        })));
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Count() < 40_000 && waited.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(10);

        Assert.Equal(40_000, Count());
        Assert.InRange(calls, 1, 1000);

        int Count()
        {
            lock (seen) return seen.Count;
        }
    }
}
