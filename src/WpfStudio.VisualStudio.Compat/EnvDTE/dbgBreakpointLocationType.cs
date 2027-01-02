namespace EnvDTE;

/// <summary>
/// What a breakpoint is set at.
/// </summary>
public enum dbgBreakpointLocationType
{
    dbgBreakpointLocationTypeNone = 1,
    dbgBreakpointLocationTypeFunction = 2,
    dbgBreakpointLocationTypeFile = 3,
    dbgBreakpointLocationTypeData = 4,
    dbgBreakpointLocationTypeAddress = 5
}
