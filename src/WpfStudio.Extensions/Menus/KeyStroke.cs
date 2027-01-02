namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A key with the ones held down.
/// </summary>
/// <param name="VirtualKey">Windows' number for the key.</param>
/// <param name="Modifiers">The keys held down.</param>
public sealed record KeyStroke(int VirtualKey, KeyStrokeModifiers Modifiers);
