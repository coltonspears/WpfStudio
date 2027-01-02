using EnvDTE;
using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The Problems pane in the automation model.
/// </summary>
internal sealed class ErrorListAutomation : AutomationObject
{
    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    public ErrorListAutomation(IAutomation automation)
        : base(automation)
    {
        Interface = PartialObject.Of<ErrorList>(this);
        ErrorItems = PartialObject.Of<ErrorItems>(new ErrorItemsAutomation(automation, this));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public ErrorList Interface { get; }

    public EnvDTE.Window Parent => DTE.Windows.Item("Error List");

    public ErrorItems ErrorItems { get; }

    public bool ShowErrors { get; set; } = true;

    public bool ShowWarnings { get; set; } = true;

    public bool ShowMessages { get; set; } = true;
}
