namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The GUIDs that Visual Studio's documentation gives to its own menus and commands.
/// </summary>
public static class CommandSets
{
    /// <summary>
    /// The menus and groups of the shell, such as the Tools menu.
    /// </summary>
    public static Guid ShellMenus { get; } = new("d309f791-903f-11d0-9efc-00a0c911004f");

    /// <summary>
    /// The commands that Visual Studio has had since its first version, such as Copy.
    /// </summary>
    public static Guid Standard97 { get; } = new("5efc7975-14bc-11cf-9b2b-00aa00573819");

    /// <summary>
    /// The commands added later, most of them of the editor.
    /// </summary>
    public static Guid Standard2K { get; } = new("1496a755-94de-11d0-8c3f-00c04fc2aae2");

    /// <summary>
    /// Stands where a command names no icon.
    /// </summary>
    public static Guid NoIcon { get; } = new("d309f794-903f-11d0-9efc-00a0c911004f");

    /// <summary>
    /// Stands where something names no parent.
    /// </summary>
    public static Guid NoGroup { get; } = new("83285929-227c-11d3-b870-00c04f79f802");

    /// <summary>
    /// Visual Studio's catalogue of icons by name.
    /// </summary>
    public static Guid ImageCatalog { get; } = new("ae27a6b0-e345-4288-96df-5eaf394ee369");
}
