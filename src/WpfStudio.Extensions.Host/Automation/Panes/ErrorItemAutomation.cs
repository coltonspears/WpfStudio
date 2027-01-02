using EnvDTE80;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// A problem in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="collection">The list it is in.</param>
/// <param name="problem">The problem.</param>
internal sealed class ErrorItemAutomation(IAutomation automation, ErrorItems collection, IdeProblem problem) : AutomationObject(automation)
{
    public ErrorItems Collection => collection;

    public string Description => problem.Text;

    public string FileName => problem.File ?? "";

    public int Line => problem.Line;

    public int Column => problem.Column;

    public string Project => problem.Project ?? "";

    public vsBuildErrorLevel ErrorLevel => problem.Severity switch
    {
        ProblemSeverity.Error   => vsBuildErrorLevel.vsBuildErrorLevelHigh,
        ProblemSeverity.Warning => vsBuildErrorLevel.vsBuildErrorLevelMedium,
        _                       => vsBuildErrorLevel.vsBuildErrorLevelLow
    };

    public void Navigate() => UiWait.For(() => Automation.Ide.Problems.GoToAsync(problem));
}
