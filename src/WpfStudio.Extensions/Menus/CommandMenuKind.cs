namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The kinds of menus.
/// </summary>
public enum CommandMenuKind
{
    /// <summary>
    /// A menu or submenu.
    /// </summary>
    Menu = 1,

    /// <summary>
    /// A button with a list, whose face is the entry chosen last.
    /// </summary>
    MenuController = 2,

    /// <summary>
    /// A toolbar.
    /// </summary>
    Toolbar = 3,

    /// <summary>
    /// A context menu.
    /// </summary>
    Context = 4,

    /// <summary>
    /// The toolbar inside a tool window.
    /// </summary>
    ToolWindowToolbar = 5,

    /// <summary>
    /// A button with a list, whose face stays pressed.
    /// </summary>
    MenuControllerLatched = 6
}
