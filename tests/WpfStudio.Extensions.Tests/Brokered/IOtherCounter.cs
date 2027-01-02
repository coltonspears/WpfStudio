namespace WpfStudio.Extensions.Tests.Brokered;

/// <summary>
/// The sample service as another extension knows it, which has its own copy of every type.
/// </summary>
public interface IOtherCounter
{
    Task<OtherCount> AddAsync(OtherCount more, CancellationToken cancellationToken = default);

    Task BreakAsync();

    Task<string[]> NamesAsync(CancellationToken cancellationToken = default);

    Task WaitAsync(CancellationToken cancellationToken = default);

    Task ForgetAsync();
}
