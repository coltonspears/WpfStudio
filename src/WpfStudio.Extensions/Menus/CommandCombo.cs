namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A dropdown on a toolbar.
/// </summary>
/// <param name="Key">Its name.</param>
/// <param name="Parent">The group it is in.</param>
/// <param name="Priority">Its place in the group, lowest first.</param>
/// <param name="Kind">What kind it is.</param>
/// <param name="Flags">How it behaves.</param>
/// <param name="ListCommandId">The command, in the same set, that answers with the list's entries.</param>
/// <param name="Width">Its width.</param>
/// <param name="Texts">Its names.</param>
public sealed record CommandCombo(
    CommandKey Key,
    CommandKey? Parent,
    int Priority,
    CommandComboKind Kind,
    CommandFlags Flags,
    int ListCommandId,
    int Width,
    CommandTexts Texts);
