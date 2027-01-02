using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The Output pane in the automation model.
/// </summary>
internal sealed class OutputWindowAutomation : AutomationObject
{
    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    public OutputWindowAutomation(IAutomation automation)
        : base(automation)
    {
        Interface = PartialObject.Of<OutputWindow>(this);
        OutputWindowPanes = PartialObject.Of<OutputWindowPanes>(new OutputPanesAutomation(automation, this));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public OutputWindow Interface { get; }

    public Window Parent => DTE.Windows.Item(EnvDTE.Constants.vsWindowKindOutput);

    public OutputWindowPanes OutputWindowPanes { get; }

    public OutputWindowPane ActivePane => OutputWindowPanes.Item(1);
}
