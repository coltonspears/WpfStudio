using EnvDTE;
using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// A pane of WpfStudio that has a counterpart in the automation model.
/// </summary>
/// <param name="Name">Its name in Visual Studio.</param>
/// <param name="Kind">Its id there.</param>
/// <param name="Type">Its type there.</param>
/// <param name="Command">The command that shows it.</param>
/// <param name="Find">Finds the object behind it.</param>
internal sealed record KnownPane(string Name, string Kind, vsWindowType Type, string Command, Func<DTE, object?> Find)
{
    /// <summary>
    /// The panes.
    /// </summary>
    public static IReadOnlyList<KnownPane> All { get; } =
    [
        new("Solution Explorer", EnvDTE.Constants.vsWindowKindSolutionExplorer, vsWindowType.vsWindowTypeSolutionExplorer, "View.SolutionExplorer", dte => ((DTE2)dte).ToolWindows.SolutionExplorer),
        new("Output", EnvDTE.Constants.vsWindowKindOutput, vsWindowType.vsWindowTypeOutput, "View.Output", dte => ((DTE2)dte).ToolWindows.OutputWindow),
        new("Error List", "", vsWindowType.vsWindowTypeToolWindow, "View.ErrorList", dte => ((DTE2)dte).ToolWindows.ErrorList)
    ];
}
