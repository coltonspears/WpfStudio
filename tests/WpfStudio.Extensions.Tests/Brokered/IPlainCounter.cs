namespace WpfStudio.Extensions.Tests.Brokered;

/// <summary>
/// The sample service as the extension knows it that offers it.
/// </summary>
internal interface IPlainCounter
{
    Task<PlainCount> AddAsync(PlainCount more, CancellationToken cancellationToken = default);

    Task BreakAsync();

    ValueTask<IReadOnlyList<string>> NamesAsync(CancellationToken cancellationToken = default);

    Task WaitAsync(CancellationToken cancellationToken = default);
}
