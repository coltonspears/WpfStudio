namespace EnvDTE;

/// <summary>
/// How the hits of a breakpoint are counted.
/// </summary>
public enum dbgHitCountType
{
    dbgHitCountTypeNone = 1,
    dbgHitCountTypeEqual = 2,
    dbgHitCountTypeGreaterOrEqual = 3,
    dbgHitCountTypeMultiple = 4
}
