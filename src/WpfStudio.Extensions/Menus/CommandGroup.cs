namespace WpfStudio.Extensions.Menus;

/// <summary>
/// Entries that stay together in a menu, between two lines.
/// </summary>
/// <param name="Key">Its name.</param>
/// <param name="Parent">The menu it is in, or null when only placements put it somewhere.</param>
/// <param name="Priority">Its place in the menu, lowest first.</param>
public sealed record CommandGroup(CommandKey Key, CommandKey? Parent, int Priority);
