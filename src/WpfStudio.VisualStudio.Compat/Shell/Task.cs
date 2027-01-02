namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// An entry of the Error List or Task List.
/// </summary>
public class Task
{
    public Task()
    {
    }

    public Task(Exception error)
    {
        Text = error?.Message;
    }

    public event EventHandler Navigate;

    public event EventHandler Deleted;

    public event EventHandler Removed;

    public event EventHandler Help;

    public TaskCategory Category { get; set; } = TaskCategory.Misc;

    public TaskPriority Priority { get; set; } = TaskPriority.Normal;

    public string Text { get; set; } = string.Empty;

    public string Document { get; set; } = string.Empty;

    public int Line { get; set; } = -1;

    public int Column { get; set; } = -1;

    public int ImageIndex { get; set; } = -1;

    public int SubcategoryIndex { get; set; }

    public string HelpKeyword { get; set; } = string.Empty;

    public bool CanDelete { get; set; }

    public bool Checked { get; set; }

    internal bool HasNavigate => Navigate is not null;

    internal void NavigateCore()
    {
        OnNavigate(EventArgs.Empty);
    }

    internal void RemovedCore()
    {
        OnRemoved(EventArgs.Empty);
    }

    protected virtual void OnNavigate(EventArgs e)
    {
        Navigate?.Invoke(this, e);
    }

    protected virtual void OnDeleted(EventArgs e)
    {
        Deleted?.Invoke(this, e);
    }

    protected virtual void OnRemoved(EventArgs e)
    {
        Removed?.Invoke(this, e);
    }

    protected virtual void OnHelp(EventArgs e)
    {
        Help?.Invoke(this, e);
    }
}
