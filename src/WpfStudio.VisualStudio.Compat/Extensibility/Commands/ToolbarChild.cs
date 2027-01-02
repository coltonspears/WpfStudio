namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Something in a toolbar.
/// </summary>
public sealed record ToolbarChild : ContainerChild
{
    /// <summary>
    /// A line between others.
    /// </summary>
    public static ToolbarChild Separator => new() { IsSeparator = true };

    /// <summary>
    /// A command.
    /// </summary>
    /// <typeparam name="T">The command's class.</typeparam>
    public static ToolbarChild Command<T>() => new() { CommandType = typeof(T) };

    /// <summary>
    /// A menu.
    /// </summary>
    /// <param name="configuration">The menu.</param>
    public static ToolbarChild Toolbar(MenuConfiguration configuration) => new() { Submenu = configuration };

    public static ToolbarChild Group(CommandGroupConfiguration commandGroupConfiguration) => new() { CommandGroup = commandGroupConfiguration };

    public static ToolbarChild Group(params GroupChild[] groupChildren) => new() { CommandGroup = new CommandGroupConfiguration { Children = groupChildren } };
}
