namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A menu.
/// </summary>
public sealed record MenuConfiguration : ControlContainerConfiguration<MenuChild>
{
    public MenuConfiguration(string displayName)
        : base(displayName)
    {
    }
}
