using Microsoft.VisualStudio.TaskStatusCenter;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Shows background jobs of extensions in the status bar.
/// </summary>
/// <param name="status">WpfStudio's status bar.</param>
public sealed class TaskCenterService(IIdeStatus status) : IVsTaskStatusCenterService
{
    /// <inheritdoc/>
    public ITaskHandler PreRegister(TaskHandlerOptions options, TaskProgressData data) => new TaskCenterJob(status, options);
}
