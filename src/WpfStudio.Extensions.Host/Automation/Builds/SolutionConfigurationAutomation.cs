namespace WpfStudio.Extensions.Host.Automation.Builds;

/// <summary>
/// A configuration of the solution, such as Debug.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="name">Its name.</param>
internal sealed class SolutionConfigurationAutomation(IAutomation automation, string name) : AutomationObject(automation)
{
    public string Name => name;

    public string PlatformName => "Any CPU";

    public void Activate() => Automation.Ide.Workspace.Configure(name);
}
