using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The problems in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="parent">The pane.</param>
internal sealed class ErrorItemsAutomation(IAutomation automation, ErrorListAutomation parent) : AutomationList<ErrorItem>(automation)
{
    public ErrorList Parent => parent.Interface;

    /// <inheritdoc/>
    protected override IReadOnlyList<ErrorItem> Items => [.. Automation.Ide.Problems.All.Select(problem => PartialObject.Of<ErrorItem>(new ErrorItemAutomation(Automation, parent.ErrorItems, problem)))];

    /// <inheritdoc/>
    protected override bool IsNamed(ErrorItem item, string name) => false;
}
