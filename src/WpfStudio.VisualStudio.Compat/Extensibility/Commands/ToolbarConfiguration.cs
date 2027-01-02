namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A toolbar.
/// </summary>
public sealed record ToolbarConfiguration : ControlContainerConfiguration<ToolbarChild>
{
    public ToolbarConfiguration(string displayName)
        : base(displayName)
    {
    }
}
