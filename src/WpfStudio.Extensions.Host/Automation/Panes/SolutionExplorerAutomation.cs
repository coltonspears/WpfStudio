using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The Solution Explorer in the automation model. It tells what is selected.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class SolutionExplorerAutomation(IAutomation automation) : AutomationObject(automation)
{
    public Window Parent => DTE.Windows.Item(EnvDTE.Constants.vsWindowKindSolutionExplorer);

    public object SelectedItems
    {
        get
        {
            var path = Automation.Ide.Workspace.SelectedPath;
            var project = path is null ? null : Automation.Projects.OwnerOf(path);
            if (path is null || project is null)
            {
                return (object[])[];
            }

            var item = new ExplorerItemAutomation(Automation, System.IO.Path.GetFileName(path), (object?)Automation.ItemAt(path) ?? Automation.Of(project));

            return (object[])[PartialObject.Of<UIHierarchyItem>(item)];
        }
    }
}
