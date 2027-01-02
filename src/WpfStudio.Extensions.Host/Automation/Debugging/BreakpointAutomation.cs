using System.Globalization;
using System.IO;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// A breakpoint.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="breakpoint">The breakpoint as it was when it was asked for.</param>
internal sealed class BreakpointAutomation(IAutomation automation, IdeBreakpoint breakpoint) : AutomationObject(automation)
{
    public Breakpoints Collection => DTE.Debugger.Breakpoints;

    /// <inheritdoc cref="Breakpoint.Parent"/>
    public Breakpoint? Parent => null;

    /// <inheritdoc cref="Breakpoint.Children"/>
    public Breakpoints Children => PartialObject.Of<Breakpoints>(new FixedList<Breakpoint>(Automation, [], item => item.Name));

    /// <inheritdoc cref="Breakpoint.FunctionName"/>
    public string FunctionName => "";

    public string Name => $"{Path.GetFileName(File)}, line {FileLine}";

    public dbgBreakpointType Type => Now.IsBound ? dbgBreakpointType.dbgBreakpointTypeBound : dbgBreakpointType.dbgBreakpointTypePending;

    public dbgBreakpointLocationType LocationType => dbgBreakpointLocationType.dbgBreakpointLocationTypeFile;

    public string File => breakpoint.Path;

    public int FileLine => breakpoint.Line;

    public int FileColumn => 1;

    public string Condition => Now.Condition;

    public dbgBreakpointConditionType ConditionType => dbgBreakpointConditionType.dbgBreakpointConditionTypeWhenTrue;

    public string Tag { get; set; } = "";

    public int CurrentHits => Now.Hits;

    public int HitCountTarget => int.TryParse(Now.HitRule.TrimStart('>', '=', '%'), CultureInfo.InvariantCulture, out var target) ? target : 0;

    public dbgHitCountType HitCountType => Now.HitRule switch
    {
        ""                            => dbgHitCountType.dbgHitCountTypeNone,
        ['>', ..]                     => dbgHitCountType.dbgHitCountTypeGreaterOrEqual,
        ['%', ..]                     => dbgHitCountType.dbgHitCountTypeMultiple,
        _                             => dbgHitCountType.dbgHitCountTypeEqual
    };

    public bool Enabled
    {
        get => Now.IsEnabled;
        set => UiWait.For(() => Automation.Ide.Debugger.SetAsync(Now with { IsEnabled = value }));
    }

    private IdeBreakpoint Now => Automation.Ide.Debugger.Breakpoints
        .FirstOrDefault(item => item.Line == breakpoint.Line && item.Path.Equals(breakpoint.Path, StringComparison.OrdinalIgnoreCase)) ?? breakpoint;

    public void Delete() => UiWait.For(() => Automation.Ide.Debugger.RemoveAsync(breakpoint));
}
