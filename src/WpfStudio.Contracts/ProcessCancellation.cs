using System.Diagnostics;

namespace WpfStudio.Contracts;

/// <summary>
/// Ends a process, with everything it started, when a token is cancelled. The kill is made inside the call that cancels, so a
/// WpfStudio that closes right after it leaves nothing running; the work that was cancelled then awaits <see cref="EndAsync"/>
/// before it reports back, so that the folder the process ran in is free again.
/// </summary>
public sealed class ProcessCancellation : IDisposable
{
    private readonly Process _process;
    private readonly Lock _gate = new();
    private readonly CancellationTokenRegistration _registration;
    private Task<bool>? _ended;

    public ProcessCancellation(Process process, CancellationToken cancellationToken)
    {
        _process = process;
        _registration = cancellationToken.Register(() => EndAsync().Forget());
    }

    /// <summary>Kills the process unless that was done already, and completes once all of it has ended.</summary>
    // One kill for both callers: a second one would find the root gone, and with it the way to what it started.
    public Task<bool> EndAsync()
    {
        lock (_gate) return _ended ??= ProcessEnding.KillTreeAsync(_process);
    }

    public void Dispose() => _registration.Dispose();
}
