using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Work under way, as older interfaces hand it out.
/// </summary>
/// <param name="running">The work.</param>
internal sealed class RunningTask(Task<object?> running) : IVsTask
{
    /// <inheritdoc/>
    public bool IsCanceled => running.IsCanceled;

    /// <inheritdoc/>
    public bool IsCompleted => running.IsCompleted;

    /// <inheritdoc/>
    public bool IsFaulted => running.IsFaulted;

    /// <inheritdoc/>
    public string Description { get; set; } = "";

    /// <inheritdoc/>
    public object? AsyncState => running.AsyncState;

    /// <inheritdoc/>
    public object? GetResult() => ThreadHelper.JoinableTaskFactory.Run(() => running);

    /// <inheritdoc/>
    public void Start()
    {
        // It runs already.
    }

    /// <inheritdoc/>
    public void Cancel()
    {
        // A package that starts can't be stopped halfway.
    }
}
