namespace WpfStudio.Extensions.Menus;

/// <summary>
/// One more place for a command, group or menu.
/// </summary>
/// <param name="Key">What is placed.</param>
/// <param name="Parent">Where it goes.</param>
/// <param name="Priority">Its place there, lowest first.</param>
public sealed record CommandPlacement(CommandKey Key, CommandKey Parent, int Priority);
