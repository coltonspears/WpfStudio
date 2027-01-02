namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What a command shows.
/// </summary>
[Flags]
public enum IconSettings
{
    None = 0,
    IconOnly = 1,
    IconAndText = 3
}
