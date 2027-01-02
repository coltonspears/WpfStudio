namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The names of a menu or command.
/// </summary>
/// <param name="ButtonText">The text shown. An ampersand marks the letter for the keyboard.</param>
/// <param name="MenuText">The text on a menu, when it differs.</param>
/// <param name="ToolTip">The text shown under the pointer.</param>
/// <param name="CommandName">The name in the keyboard settings.</param>
/// <param name="CanonicalName">The name to type, in English.</param>
/// <param name="LocalizedName">The name to type, in the extension's language.</param>
public sealed record CommandTexts(
    string ButtonText,
    string MenuText = "",
    string ToolTip = "",
    string CommandName = "",
    string CanonicalName = "",
    string LocalizedName = "");
