namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>
/// A value as the debugger lists it. <paramref name="Reference"/> is above zero when it has members to read;
/// <paramref name="EvaluateName"/> is an expression that reads it again in its frame, empty when the debugger gave none.
/// </summary>
public sealed record DebugVisualiserValue(string Name, string Value, string Type, int Reference, string EvaluateName = "")
{
    /// <summary>A string, a number, null or anything else shown whole on its line, as opposed to an object with members.</summary>
    public bool IsPrimitive => Reference <= 0 || DebugVisualiserClassifier.IsStringType(Type) || Value == "null";
}

/// <summary>
/// Where a visualiser reads a value it shows: the members the debugger lists, and expressions it evaluates. It reads
/// only; nothing here runs the program's own methods beyond what the debugger itself does to list members.
/// The values belong to one stop of the program: once it moves on, every read fails and <see cref="Expired"/> is raised.
/// </summary>
public interface IDebugVisualiserSource
{
    /// <summary>The members of a value, <paramref name="count"/> from <paramref name="start"/>, in the debugger's order.</summary>
    Task<IReadOnlyList<DebugVisualiserValue>> ReadChildrenAsync(int reference, int start, int count, CancellationToken cancellationToken);
    /// <summary>Evaluates an expression in the frame the value was read in, for a value the listing printed only the start of.</summary>
    Task<DebugVisualiserValue> EvaluateAsync(string expression, CancellationToken cancellationToken);
    /// <summary>False once the program has continued or the session ended since the value was read.</summary>
    bool IsCurrent { get; }
    /// <summary>Raised once, on the UI thread, when the values stop being valid, with the reason in words for the user.</summary>
    event Action<string>? Expired;
}
