using WpfStudio.Extensions.Host.Brokered;

namespace WpfStudio.Extensions.Tests.Brokered;

/// <summary>
/// A service as an extension sees it that has its own copy of every type.
/// </summary>
public sealed class ServiceProxyTests
{
    private readonly PlainCounter _counter = new();

    [Fact]
    public async Task ValuesAreCopiedBothWays()
    {
        var shown = Show();

        await shown.AddAsync(new OtherCount { Name = "tea", Count = 2 }, CancellationToken.None);
        var count = await shown.AddAsync(new OtherCount { Name = "tea", Count = 3 }, CancellationToken.None);

        Assert.Equal("tea", count.Name);
        Assert.Equal(5, count.Count);
    }

    [Fact]
    public async Task KindOfTaskAndListMayDiffer() => Assert.Equal(["one", "two"], await Show().NamesAsync(CancellationToken.None));

    [Fact]
    public async Task ErrorReachesTheCaller() =>
        Assert.Equal("It broke.", (await Assert.ThrowsAsync<InvalidOperationException>(() => Show().BreakAsync())).Message);

    [Fact]
    public async Task CallCanBeCancelled()
    {
        using var source = new CancellationTokenSource();
        var waiting = Show().WaitAsync(source.Token);

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public void MissingMethodIsNamed() =>
        Assert.Contains("ForgetAsync", Assert.Throws<MissingMethodException>(() => { _ = Show().ForgetAsync(); }).Message, StringComparison.Ordinal);

    [Fact]
    public void ServiceIsDisposedWithItsProxy()
    {
        (Show() as IDisposable)?.Dispose();

        Assert.True(_counter.IsDisposed);
    }

    private IOtherCounter Show() => ServiceProxy.Of<IOtherCounter>(_counter);
}
