namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The kinds of dropdowns on toolbars.
/// </summary>
public enum CommandComboKind
{
    /// <summary>
    /// The package gives the list, and only its entries can be chosen.
    /// </summary>
    DropDownCombo = 0x10,

    /// <summary>
    /// The IDE remembers what was typed.
    /// </summary>
    MruCombo = 0x20,

    /// <summary>
    /// The package gives the list, and other text can be typed.
    /// </summary>
    DynamicCombo = 0x30,

    /// <summary>
    /// Like <see cref="DropDownCombo"/>, with the position of the choice in place of its text.
    /// </summary>
    IndexCombo = 0x40
}
