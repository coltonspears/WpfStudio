namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Something in a menu.
/// </summary>
public sealed record MenuChild : ContainerChild
{
    /// <summary>
    /// A line between others.
    /// </summary>
    public static MenuChild Separator => new() { IsSeparator = true };

    /// <summary>
    /// A command.
    /// </summary>
    /// <typeparam name="T">The command's class.</typeparam>
    public static MenuChild Command<T>() => new() { CommandType = typeof(T) };

    /// <summary>
    /// A menu.
    /// </summary>
    /// <param name="configuration">The menu.</param>
    public static MenuChild Menu(MenuConfiguration configuration) => new() { Submenu = configuration };

    public static MenuChild Group(CommandGroupConfiguration commandGroupConfiguration) => new() { CommandGroup = commandGroupConfiguration };

    public static MenuChild Group(params GroupChild[] groupChildren) => new() { CommandGroup = new CommandGroupConfiguration { Children = groupChildren } };
}
