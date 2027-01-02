namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Calls an extension in the background, one call after the other.
/// </summary>
/// <param name="owner">The name of the extension.</param>
/// <param name="troubles">Hears of what goes wrong.</param>
internal sealed class SerialWork(string owner, ITroubles troubles)
{
    private readonly Lock _gate = new();
    private Task _last = Task.CompletedTask;

    /// <summary>
    /// Adds a call behind those that wait.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <returns>Ends with the call, also when it failed.</returns>
    public Task AddAsync(Func<Task> call)
    {
        lock (_gate)
        {
            _last = RunAfterAsync(_last, call);

            return _last;
        }
    }

    private async Task RunAfterAsync(Task before, Func<Task> call)
    {
        await before.ConfigureAwait(false);
        try
        {
            await Task.Run(call).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            troubles.Tell(owner, error);
        }
    }
}
