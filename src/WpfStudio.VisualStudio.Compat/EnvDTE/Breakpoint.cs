namespace EnvDTE;

/// <summary>
/// A place where programs stop.
/// </summary>
public interface Breakpoint
{
    DTE DTE { get; }

    Breakpoint Parent { get; }

    Breakpoints Collection { get; }

    Breakpoints Children { get; }

    dbgBreakpointType Type { get; }

    string Name { get; set; }

    dbgBreakpointLocationType LocationType { get; }

    string FunctionName { get; }

    string File { get; }

    int FileLine { get; }

    int FileColumn { get; }

    string Condition { get; }

    dbgBreakpointConditionType ConditionType { get; }

    string Language { get; }

    string Tag { get; set; }

    int CurrentHits { get; }

    int HitCountTarget { get; }

    dbgHitCountType HitCountType { get; }

    bool Enabled { get; set; }

    void Delete();

    void ResetHitCount();
}
