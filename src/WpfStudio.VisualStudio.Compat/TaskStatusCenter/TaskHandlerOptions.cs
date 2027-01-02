namespace Microsoft.VisualStudio.TaskStatusCenter;

/// <summary>
/// How a long job shows.
/// </summary>
public struct TaskHandlerOptions
{
    public string Title;
    public Action<System.Threading.Tasks.Task> DisplayTaskDetails;
}
