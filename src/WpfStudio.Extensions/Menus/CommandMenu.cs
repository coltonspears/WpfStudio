namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A menu, toolbar or context menu.
/// </summary>
/// <param name="Key">Its name.</param>
/// <param name="Parent">The group it is in, or null when it stands by itself.</param>
/// <param name="Priority">Its place in the group, lowest first.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Flags">How it behaves.</param>
/// <param name="Texts">Its names.</param>
public sealed record CommandMenu(CommandKey Key, CommandKey? Parent, int Priority, CommandMenuKind Kind, CommandFlags Flags, CommandTexts Texts);
