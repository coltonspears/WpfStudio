namespace EnvDTE;

/// <summary>
/// A pane of the Output window.
/// </summary>
public interface OutputWindowPane
{
    string Name { get; }

    DTE DTE { get; }

    OutputWindowPanes Collection { get; }

    string Guid { get; }

    TextDocument TextDocument { get; }

    void OutputString(string Text);

    void ForceItemsToTaskList();

    void Activate();

    void Clear();
}
