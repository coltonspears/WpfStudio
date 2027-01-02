namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What a command can do besides running.
/// </summary>
[Flags]
public enum CommandFlags
{
    None = 0,
    CanSelect = 1,
    CanToggle = 2
}
