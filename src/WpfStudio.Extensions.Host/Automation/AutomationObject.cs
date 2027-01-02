using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The base of every object of the automation model. Each has the top of the model under these names.
/// </summary>
/// <param name="automation">The model.</param>
internal abstract class AutomationObject(IAutomation automation)
{
    /// <summary>
    /// The top of the model.
    /// </summary>
    public DTE DTE => Automation.Dte;

    /// <summary>
    /// The model.
    /// </summary>
    protected IAutomation Automation { get; } = automation;
}
