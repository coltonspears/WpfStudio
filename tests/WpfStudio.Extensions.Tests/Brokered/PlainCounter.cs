namespace WpfStudio.Extensions.Tests.Brokered;

/// <summary>
/// The sample service.
/// </summary>
internal sealed class PlainCounter : IPlainCounter, IDisposable
{
    private int _count;

    public bool IsDisposed { get; private set; }

    public async Task<PlainCount> AddAsync(PlainCount more, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        _count += more.Count;

        return new PlainCount { Name = more.Name, Count = _count };
    }

    public Task BreakAsync() => throw new InvalidOperationException("It broke.");

    public ValueTask<IReadOnlyList<string>> NamesAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<string>>(["one", "two"]);

    public Task WaitAsync(CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);

    public void Dispose() => IsDisposed = true;
}
