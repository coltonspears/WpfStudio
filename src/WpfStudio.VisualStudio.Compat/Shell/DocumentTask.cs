namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// An entry that belongs to a place in a document.
/// </summary>
public class DocumentTask : Task
{
    public DocumentTask()
    {
    }

    public DocumentTask(Exception error)
        : base(error)
    {
    }
}
