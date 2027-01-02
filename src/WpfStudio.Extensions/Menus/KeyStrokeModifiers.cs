namespace WpfStudio.Extensions.Menus;

/// <summary>
/// The keys held down together with another one.
/// </summary>
[Flags]
public enum KeyStrokeModifiers
{
    /// <summary>
    /// None.
    /// </summary>
    None = 0,

    /// <summary>
    /// Alt.
    /// </summary>
    Alt = 1,

    /// <summary>
    /// Shift.
    /// </summary>
    Shift = 2,

    /// <summary>
    /// Ctrl.
    /// </summary>
    Control = 4
}
