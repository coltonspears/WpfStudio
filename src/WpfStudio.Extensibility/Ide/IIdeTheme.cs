namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The colours and icons of the window.
/// </summary>
public interface IIdeTheme
{
    /// <summary>
    /// Finds a colour of the theme.
    /// </summary>
    /// <param name="name">The name of one of WpfStudio's brushes without its ending, such as "Surface".</param>
    /// <returns>The colour as 0xAARRGGBB.</returns>
    uint ColorOf(string name);

    /// <summary>
    /// Draws one of WpfStudio's icons.
    /// </summary>
    /// <param name="name">The icon's name.</param>
    /// <returns>The picture, or null when there is no such icon.</returns>
    object? DrawIcon(string name);
}
