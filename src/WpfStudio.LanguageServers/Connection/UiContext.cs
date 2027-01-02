namespace WpfStudio.LanguageServers.Connection;

/// <summary>
/// The thread that this was made on.
/// </summary>
internal sealed class UiContext : IUiContext
{
    private readonly SynchronizationContext _context = SynchronizationContext.Current ?? throw new InvalidOperationException("Language servers have to be set up on the UI thread.");

    /// <inheritdoc/>
    public Task<T> RunAsync<T>(Func<Task<T>> run)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Post(_ => _ = FinishAsync(run, result), null);

        return result.Task;
    }

    /// <inheritdoc/>
    public void Post(Action run) => _context.Post(_ => run(), null);

    private static async Task FinishAsync<T>(Func<Task<T>> run, TaskCompletionSource<T> result)
    {
        try
        {
            result.SetResult(await run());
        }
        catch (Exception error)
        {
            result.SetException(error);
        }
    }
}
