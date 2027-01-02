using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// An entry of the Error List.
/// </summary>
public class ErrorTask : DocumentTask
{
    public ErrorTask()
    {
    }

    public ErrorTask(Exception error)
        : base(error)
    {
    }

    public TaskErrorCategory ErrorCategory { get; set; }

    public IVsHierarchy HierarchyItem { get; set; }
}
