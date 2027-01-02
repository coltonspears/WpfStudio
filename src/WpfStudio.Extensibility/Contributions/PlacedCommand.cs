namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Puts a command into a menu.
/// </summary>
/// <param name="Slot">Where it goes.</param>
/// <param name="Command">The command.</param>
public sealed record PlacedCommand(MenuSlot Slot, ContributedCommand Command) : MenuPlacement(Slot);
