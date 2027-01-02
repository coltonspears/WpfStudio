using EnvDTE;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// A source of the Output pane in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="collection">The list it is in.</param>
/// <param name="pane">The source.</param>
internal sealed class OutputPaneAutomation(IAutomation automation, OutputWindowPanes collection, OutputPane pane) : AutomationObject(automation)
{
    public OutputWindowPanes Collection => collection;

    public string Name => pane.Name;

    public string Guid => pane.Id.ToString("B").ToUpperInvariant();

    public void OutputString(string Text) => pane.OutputString(Text);

    public void Activate() => pane.Activate();

    public void Clear() => pane.Clear();

    public void ForceItemsToTaskList() => pane.FlushToTaskList();
}
