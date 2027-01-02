namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A command that can be chosen.
/// </summary>
/// <param name="Key">Its name.</param>
/// <param name="Parent">The group it is in, or null when only placements put it somewhere.</param>
/// <param name="Priority">Its place in the group, lowest first.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Flags">How it behaves.</param>
/// <param name="Icon">Its icon, or null when it has none.</param>
/// <param name="Texts">Its names.</param>
public sealed record CommandButton(
    CommandKey Key,
    CommandKey? Parent,
    int Priority,
    CommandButtonKind Kind,
    CommandFlags Flags,
    CommandKey? Icon,
    CommandTexts Texts);
