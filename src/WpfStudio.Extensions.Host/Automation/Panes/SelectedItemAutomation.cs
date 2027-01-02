using EnvDTE;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// A selected project, folder or file.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="project">The project.</param>
/// <param name="node">What is selected in it.</param>
internal sealed class SelectedItemAutomation(IAutomation automation, ProjectObject project, ProjectNode node) : AutomationObject(automation)
{
    public SelectedItems Collection => DTE.SelectedItems;

    public string Name => node.Name;

    public short InfoCount => 1;

    public Project? Project => node.Kind == ItemKind.Root ? Automation.Of(project) : null;

    public ProjectItem? ProjectItem => node.Kind == ItemKind.Root ? null : Automation.Of(project, node);
}
