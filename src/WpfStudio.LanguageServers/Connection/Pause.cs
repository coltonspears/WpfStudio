namespace WpfStudio.LanguageServers.Connection;

/// <summary>
/// Runs something on the UI thread once nothing has happened for a moment.
/// </summary>
internal sealed class Pause : IDisposable
{
    private readonly TimeSpan _time;
    private readonly Timer _timer;

    /// <summary>
    /// Makes the pause. It begins with <see cref="Restart"/>.
    /// </summary>
    /// <param name="ui">The UI thread.</param>
    /// <param name="time">How long nothing has to happen.</param>
    /// <param name="run">What to run.</param>
    public Pause(IUiContext ui, TimeSpan time, Action run)
    {
        _time = time;
        _timer = new Timer(_ => ui.Post(run));
    }

    /// <summary>
    /// Something has happened, so the time starts again. It can be called from any thread.
    /// </summary>
    public void Restart() => _timer.Change(_time, Timeout.InfiniteTimeSpan);

    /// <inheritdoc/>
    public void Dispose() => _timer.Dispose();
}
