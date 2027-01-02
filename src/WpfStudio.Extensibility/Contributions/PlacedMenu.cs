namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Puts a menu into another one.
/// </summary>
/// <param name="Slot">Where it goes.</param>
/// <param name="Menu">The menu.</param>
public sealed record PlacedMenu(MenuSlot Slot, ContributedMenu Menu) : MenuPlacement(Slot);
