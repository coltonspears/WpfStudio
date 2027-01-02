namespace Microsoft.VisualStudio.TaskStatusCenter;

/// <summary>
/// A long job that shows at the bottom of the window.
/// </summary>
public interface ITaskHandler
{
    TaskHandlerOptions Options { get; }

    IProgress<TaskProgressData> Progress { get; }

    System.Threading.CancellationToken UserCancellation { get; }

    void RegisterTask(System.Threading.Tasks.Task task);
}
