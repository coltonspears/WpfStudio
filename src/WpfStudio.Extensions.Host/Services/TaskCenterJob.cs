using Microsoft.VisualStudio.TaskStatusCenter;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// A background job of an extension.
/// </summary>
internal sealed class TaskCenterJob : ITaskHandler
{
    private readonly IIdeProgress _job;

    /// <summary>
    /// Shows the job.
    /// </summary>
    /// <param name="status">WpfStudio's status bar.</param>
    /// <param name="options">How the job shows.</param>
    public TaskCenterJob(IIdeStatus status, TaskHandlerOptions options)
    {
        Options = options;
        _job = status.Begin(options.Title ?? "");
        Progress = new Progress<TaskProgressData>(data => _job.Report(data.ProgressText ?? "", data.PercentComplete / 100.0));
    }

    /// <inheritdoc/>
    public TaskHandlerOptions Options { get; }

    /// <inheritdoc/>
    public IProgress<TaskProgressData> Progress { get; }

    /// <inheritdoc/>
    public CancellationToken UserCancellation => CancellationToken.None;

    /// <inheritdoc/>
    public void RegisterTask(Task task) =>
        _ = task.ContinueWith(_ => _job.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
}
