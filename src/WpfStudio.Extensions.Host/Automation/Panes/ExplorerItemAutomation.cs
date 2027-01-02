namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// An entry of the Solution Explorer in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="name">What it shows.</param>
/// <param name="item">The project or file behind it.</param>
internal sealed class ExplorerItemAutomation(IAutomation automation, string name, object item) : AutomationObject(automation)
{
    public string Name => name;

    public object Object => item;

    public bool IsSelected => true;
}
