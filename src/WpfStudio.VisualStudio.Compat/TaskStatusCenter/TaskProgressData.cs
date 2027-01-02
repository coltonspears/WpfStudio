namespace Microsoft.VisualStudio.TaskStatusCenter;

/// <summary>
/// How far a long job is.
/// </summary>
public struct TaskProgressData
{
    public bool CanBeCanceled;
    public int? PercentComplete;
    public string ProgressText;
}
