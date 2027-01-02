namespace EnvDTE;

/// <summary>
/// A value of a program that is paused.
/// </summary>
public interface Expression
{
    DTE DTE { get; }

    Debugger Parent { get; }

    Expressions Collection { get; }

    string Name { get; }

    string Type { get; }

    string Value { get; set; }

    bool IsValidValue { get; }

    Expressions DataMembers { get; }
}
