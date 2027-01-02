using EnvDTE;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The sources of the Output pane in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="window">The pane.</param>
internal sealed class OutputPanesAutomation(IAutomation automation, OutputWindowAutomation window) : AutomationList<OutputWindowPane>(automation)
{
    public OutputWindow Parent => window.Interface;

    /// <inheritdoc/>
    protected override IReadOnlyList<OutputWindowPane> Items => [.. Automation.Output.Panes.Select(Of)];

    public OutputWindowPane Add(string Name)
    {
        var id = Guid.NewGuid();
        Automation.Output.CreatePane(ref id, Name, fInitVisible: 1, fClearWithSolution: 0);

        return Of(Automation.Output.Panes.Single(pane => pane.Id == id));
    }

    /// <inheritdoc/>
    protected override bool IsNamed(OutputWindowPane item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || item.Guid.Equals(name, StringComparison.OrdinalIgnoreCase);

    private OutputWindowPane Of(OutputPane pane) => PartialObject.Of<OutputWindowPane>(new OutputPaneAutomation(Automation, window.OutputWindowPanes, pane));
}
