namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Where a group of commands goes.
/// </summary>
public abstract record GroupPlacement
{
    internal string Place { get; init; } = "";

    internal string Parent { get; init; } = "";

    internal Guid Set { get; init; }

    internal uint Id { get; init; }

    internal uint Priority { get; init; }

    /// <summary>
    /// A menu of Visual Studio.
    /// </summary>
    /// <param name="guid">The set that the menu is in.</param>
    /// <param name="id">The menu.</param>
    /// <param name="priority">The group's order among the others there.</param>
    public static GroupPlacement VsctParent(Guid guid, uint id, ushort priority) => new PlacedGroup { Set = guid, Id = id, Priority = priority };

    /// <summary>
    /// A menu of an extension.
    /// </summary>
    /// <param name="configuration">The menu.</param>
    /// <param name="relativeDisplayOrder">The group's order among the others there.</param>
    public static GroupPlacement Menu(MenuConfiguration configuration, uint relativeDisplayOrder = 0) => new PlacedGroup { Parent = configuration.DisplayName, Priority = relativeDisplayOrder };

    /// <summary>
    /// A toolbar of an extension.
    /// </summary>
    /// <param name="configuration">The toolbar.</param>
    /// <param name="relativeDisplayOrder">The group's order among the others there.</param>
    public static GroupPlacement Toolbar(ToolbarConfiguration configuration, uint relativeDisplayOrder = 0) => new PlacedGroup { Parent = configuration.DisplayName, Priority = relativeDisplayOrder };

    /// <summary>
    /// Places that are always there.
    /// </summary>
    public static class KnownPlacements
    {
        public static GroupPlacement ToolsMenu => new PlacedGroup { Place = "Tools" };

        public static GroupPlacement ExtensionsMenu => new PlacedGroup { Place = "Extensions" };

        public static GroupPlacement ViewOtherWindowsMenu => new PlacedGroup { Place = "View" };
    }

    private sealed record PlacedGroup : GroupPlacement;
}
