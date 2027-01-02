namespace WpfStudio.Extensibility.Ide.Debugging;

/// <summary>
/// A value of the paused program.
/// </summary>
/// <param name="Name">The variable, member or expression.</param>
/// <param name="Value">Its value as text.</param>
/// <param name="Type">Its type, or empty.</param>
/// <param name="Reference">Asks for its members, or 0 when it has none.</param>
public sealed record IdeValue(string Name, string Value, string Type, int Reference);
