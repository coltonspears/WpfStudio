namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Takes the entries that extensions show.
/// </summary>
internal interface ITaskSink
{
    void Changed(TaskProvider provider);

    void Removed(TaskProvider provider);

    void Show();

    void Open(Task task);
}
