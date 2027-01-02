using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The tabs and panes in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class WindowsAutomation(IAutomation automation) : AutomationList<Window>(automation)
{
    private readonly List<Window> _panes = [.. KnownPane.All.Select(pane => PartialObject.Of<EnvDTE80.Window2>(new PaneWindowAutomation(automation, pane)))];

    public DTE Parent => DTE;

    /// <inheritdoc/>
    protected override IReadOnlyList<Window> Items => [.. _panes, .. Automation.Running.All.Select(document => Automation.Of(document).ActiveWindow)];

    /// <inheritdoc/>
    protected override bool IsNamed(Window item, string name) => item.ObjectKind.Equals(name, StringComparison.OrdinalIgnoreCase) || item.Caption.Equals(name, StringComparison.OrdinalIgnoreCase);
}
