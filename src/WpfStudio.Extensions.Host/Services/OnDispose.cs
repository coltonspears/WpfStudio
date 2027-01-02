namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Does something once, when it is disposed.
/// </summary>
/// <param name="action">What to do.</param>
public sealed class OnDispose(Action action) : IDisposable
{
    private Action? _action = action;

    /// <inheritdoc/>
    public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
}
