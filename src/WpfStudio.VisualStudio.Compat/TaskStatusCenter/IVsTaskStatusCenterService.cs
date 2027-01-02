namespace Microsoft.VisualStudio.TaskStatusCenter;

/// <summary>
/// Shows long jobs at the bottom of the window.
/// </summary>
public interface IVsTaskStatusCenterService
{
    ITaskHandler PreRegister(TaskHandlerOptions options, TaskProgressData data);
}
