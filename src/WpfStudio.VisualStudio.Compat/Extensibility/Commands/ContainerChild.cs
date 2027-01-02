namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Something in a menu or a toolbar.
/// </summary>
public abstract record ContainerChild
{
    internal Type CommandType { get; init; }

    internal MenuConfiguration Submenu { get; init; }

    internal CommandGroupConfiguration CommandGroup { get; init; }

    internal bool IsSeparator { get; init; }
}
