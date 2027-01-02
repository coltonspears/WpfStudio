namespace WpfStudio.LanguageServers.Connection;

/// <summary>
/// Runs on the UI thread what comes from a server.
/// </summary>
internal interface IUiContext
{
    /// <summary>
    /// Runs something there and waits for its result.
    /// </summary>
    /// <typeparam name="T">The result.</typeparam>
    /// <param name="run">What to run.</param>
    Task<T> RunAsync<T>(Func<Task<T>> run);

    /// <summary>
    /// Runs something there, after what was posted before.
    /// </summary>
    /// <param name="run">What to run.</param>
    void Post(Action run);
}
