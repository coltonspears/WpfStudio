namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The kinds of buttons.
/// </summary>
public enum CommandButtonKind
{
    /// <summary>
    /// A plain button.
    /// </summary>
    Button = 1,

    /// <summary>
    /// A button that opens a menu.
    /// </summary>
    MenuButton = 2,

    /// <summary>
    /// A button with a coloured swatch.
    /// </summary>
    Swatch = 3,

    /// <summary>
    /// A button with a list beside it.
    /// </summary>
    SplitDropDown = 4
}
