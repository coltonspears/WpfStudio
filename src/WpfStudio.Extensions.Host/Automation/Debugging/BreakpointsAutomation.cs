using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// The breakpoints of the solution.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class BreakpointsAutomation(IAutomation automation) : AutomationList<Breakpoint>(automation)
{
    public EnvDTE.Debugger Parent => DTE.Debugger;

    /// <inheritdoc/>
    protected override IReadOnlyList<Breakpoint> Items => [.. Automation.Ide.Debugger.Breakpoints.Select(ObjectOf)];

    public Breakpoints Add(
        string Function = "",
        string File = "",
        int Line = 1,
        int Column = 1,
        string Condition = "",
        dbgBreakpointConditionType ConditionType = dbgBreakpointConditionType.dbgBreakpointConditionTypeWhenTrue,
        string Language = "",
        string Data = "",
        int DataCount = 1,
        string Address = "",
        int HitCount = 0,
        dbgHitCountType HitCountType = dbgHitCountType.dbgHitCountTypeNone)
    {
        if (string.IsNullOrEmpty(File))
        {
            throw new NotSupportedException("Extensions can only set breakpoints by file and line in WpfStudio.");
        }

        var breakpoint = new IdeBreakpoint(File, Line)
        {
            Condition = Condition ?? "",
            HitRule = HitCountType switch
            {
                dbgHitCountType.dbgHitCountTypeEqual          => $"{HitCount}",
                dbgHitCountType.dbgHitCountTypeGreaterOrEqual => $">={HitCount}",
                dbgHitCountType.dbgHitCountTypeMultiple       => $"%{HitCount}",
                _                                             => ""
            }
        };
        UiWait.For(() => Automation.Ide.Debugger.SetAsync(breakpoint));

        return PartialObject.Of<Breakpoints>(new FixedList<Breakpoint>(Automation, [ObjectOf(breakpoint)], item => item.Name));
    }

    /// <inheritdoc/>
    protected override bool IsNamed(Breakpoint item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private Breakpoint ObjectOf(IdeBreakpoint breakpoint) => PartialObject.Of<Breakpoint>(new BreakpointAutomation(Automation, breakpoint));
}
