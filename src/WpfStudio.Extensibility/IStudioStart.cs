namespace WpfStudio.Extensibility;

/// <summary>
/// A part of an extension that has something to do as soon as the extension runs.
/// </summary>
public interface IStudioStart
{
    /// <summary>
    /// Does it. Begins on the UI thread, and nothing waits for it.
    /// </summary>
    /// <param name="cancellationToken">The window closes.</param>
    Task StartAsync(CancellationToken cancellationToken = default);
}
