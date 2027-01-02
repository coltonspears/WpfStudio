namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Puts something into a menu.
/// </summary>
/// <param name="Slot">Where it goes.</param>
public abstract record MenuPlacement(MenuSlot Slot);
