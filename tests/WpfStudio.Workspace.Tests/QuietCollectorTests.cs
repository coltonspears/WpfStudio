using WpfStudio.Contracts.Diagnostics;

namespace WpfStudio.Workspace.Tests;

/// <summary>The worker gives memory back only when it has been idle for a while and there is something to give.</summary>
public sealed class QuietCollectorTests
{
    private TimeSpan _processor;
    private long _allocated;
    private int _collections;

    private QuietCollector Create() => new(new PerfMonitor("worker"), () => (_processor, _allocated), () => _collections++);

    private void Check(QuietCollector collector, int times, int busyMilliseconds = 0)
    {
        for (var check = 0; check < times; check++)
        {
            _processor += TimeSpan.FromMilliseconds(busyMilliseconds);
            collector.Check();
        }
    }

    [Fact]
    public void CollectsOnceAfterTheWorkIsDone()
    {
        using var collector = Create();
        _allocated = QuietCollector.WorthCollecting * 4;
        Check(collector, 10, busyMilliseconds: 3_000);
        Assert.Equal(0, _collections);
        Check(collector, QuietCollector.QuietChecks - 1);
        Assert.Equal(0, _collections);
        Check(collector, 20);
        Assert.Equal(1, _collections);
    }

    [Fact]
    public void WorkInBetweenStartsTheWaitAgain()
    {
        using var collector = Create();
        _allocated = QuietCollector.WorthCollecting;
        Check(collector, QuietCollector.QuietChecks - 1);
        Check(collector, 1, busyMilliseconds: 500);
        Check(collector, QuietCollector.QuietChecks - 1);
        Assert.Equal(0, _collections);
        Check(collector, 1);
        Assert.Equal(1, _collections);
    }

    [Fact]
    public void LeavesALittleGarbageAlone()
    {
        using var collector = Create();
        _allocated = QuietCollector.WorthCollecting;
        Check(collector, QuietCollector.QuietChecks);
        Assert.Equal(1, _collections);
        _allocated += QuietCollector.WorthCollecting / 2;
        Check(collector, QuietCollector.QuietChecks * 3);
        Assert.Equal(1, _collections);
        _allocated += QuietCollector.WorthCollecting / 2;
        Check(collector, QuietCollector.QuietChecks * 3);
        Assert.Equal(2, _collections);
    }
}
