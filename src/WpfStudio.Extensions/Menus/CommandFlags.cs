namespace WpfStudio.Extensions.Menus;

/// <summary>
/// How a menu or command behaves, as the menu table stores it.
/// </summary>
[Flags]
public enum CommandFlags : uint
{
    /// <summary>
    /// Nothing special.
    /// </summary>
    None = 0,

    /// <summary>
    /// The text changes while the extension runs.
    /// </summary>
    TextChanges = 0x8,

    /// <summary>
    /// Disabled until the package says otherwise.
    /// </summary>
    DefaultDisabled = 0x10,

    /// <summary>
    /// The package, or a visibility rule, may hide it.
    /// </summary>
    DynamicVisibility = 0x20,

    /// <summary>
    /// Hidden until the package, or a visibility rule, shows it.
    /// </summary>
    DefaultInvisible = 0x40,

    /// <summary>
    /// The first of a list of entries the package adds while it runs.
    /// </summary>
    DynamicItemStart = 0x100,

    /// <summary>
    /// Shown in no menu, only offered where commands are searched.
    /// </summary>
    CommandWellOnly = 0x200,

    /// <summary>
    /// Shown as an icon.
    /// </summary>
    Pict = 0x400,

    /// <summary>
    /// Shown as text.
    /// </summary>
    TextOnly = 0x800,

    /// <summary>
    /// Takes arguments when typed as a command.
    /// </summary>
    AllowParams = 0x1000,

    /// <summary>
    /// The package is asked each time and not only when something changed.
    /// </summary>
    DontCache = 0x8000,

    /// <summary>
    /// The icon is one of Visual Studio's own by name, not a picture in the package.
    /// </summary>
    IconIsMoniker = 0x80000000
}
