using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// What is selected in the Solution Explorer.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class SelectedItemsAutomation(IAutomation automation) : AutomationList<SelectedItem>(automation)
{
    public DTE Parent => DTE;

    public bool MultiSelect => false;

    /// <inheritdoc/>
    protected override IReadOnlyList<SelectedItem> Items
    {
        get
        {
            if (Automation.Ide.Workspace.SelectedPath is not { } path || Automation.Projects.OwnerOf(path) is not { } project || project.Tree.Find(path) is not { } node)
            {
                return [];
            }

            return [PartialObject.Of<SelectedItem>(new SelectedItemAutomation(Automation, project, node))];
        }
    }

    /// <inheritdoc/>
    protected override bool IsNamed(SelectedItem item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
