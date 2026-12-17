namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// Runs a check of the latest typed value only: each run cancels the one before it, waits a moment for typing to pause, and
/// hands its answer on only if nothing newer started. The answer is handed on where <see cref="RunAsync{T}"/> was awaited
/// from, so a view model that starts it on the UI thread gets it there.
/// </summary>
public sealed class ChoiceInputLatest
{
    private CancellationTokenSource? _current;

    /// <summary>How long typing has to pause before the check starts.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(150);

    public async Task RunAsync<T>(Func<CancellationToken, Task<T>> check, Action<T> apply)
    {
        var source = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _current, source);
        // Cancelled, not disposed: the run it belonged to may still be reading its token.
        previous?.Cancel();
        var token = source.Token;
        try
        {
            if (Pause > TimeSpan.Zero) await Task.Delay(Pause, token);
            var answer = await check(token);
            if (!token.IsCancellationRequested) apply(answer);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    /// <summary>Drops the check that is running, so its answer is never applied.</summary>
    public void Cancel()
    {
        Interlocked.Exchange(ref _current, null)?.Cancel();
    }
}
