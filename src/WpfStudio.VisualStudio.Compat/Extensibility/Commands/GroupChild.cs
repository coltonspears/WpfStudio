namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// Something in a group of commands.
/// </summary>
public sealed record GroupChild : ContainerChild
{
    /// <summary>
    /// A command.
    /// </summary>
    /// <typeparam name="T">The command's class.</typeparam>
    public static GroupChild Command<T>() => new() { CommandType = typeof(T) };

    /// <summary>
    /// A menu.
    /// </summary>
    /// <param name="configuration">The menu.</param>
    public static GroupChild Menu(MenuConfiguration configuration) => new() { Submenu = configuration };
}
