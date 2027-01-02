namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The menus that extensions open themselves. Members must be called on the UI thread.
/// </summary>
public interface IIdeMenus
{
    /// <summary>
    /// Shows a menu and waits until it has closed and the chosen command has begun.
    /// </summary>
    /// <param name="place">The place in the menus whose commands it has, such as the id that <see cref="IStudioBuilder.AddMenu"/> gives.</param>
    /// <param name="point">Where the menu goes.</param>
    /// <returns>False when the place has no commands now.</returns>
    bool Show(string place, ScreenPoint point);
}
