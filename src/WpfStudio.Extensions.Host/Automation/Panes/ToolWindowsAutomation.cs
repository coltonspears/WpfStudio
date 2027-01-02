using EnvDTE;
using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The panes that the automation model knows by their own types.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class ToolWindowsAutomation(IAutomation automation) : AutomationObject(automation)
{
    public ErrorList ErrorList { get; } = new ErrorListAutomation(automation).Interface;

    public OutputWindow OutputWindow { get; } = new OutputWindowAutomation(automation).Interface;

    public UIHierarchy SolutionExplorer { get; } = PartialObject.Of<UIHierarchy>(new SolutionExplorerAutomation(automation));

    public object GetToolWindow(string Name) => DTE.Windows.Item(Name).Object;
}
