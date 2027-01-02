namespace WpfStudio.Extensions.Themes;

/// <summary>
/// One color of a Visual Studio theme.
/// </summary>
/// <param name="Category">The group it belongs to, such as "Environment".</param>
/// <param name="Name">Its name within the group, such as "ToolWindowBackground".</param>
public sealed record ThemeColor(string Category, string Name)
{
    /// <summary>
    /// The color behind, as alpha, red, green and blue. Null when the theme leaves it to Visual Studio.
    /// </summary>
    public uint? Background { get; init; }

    /// <summary>
    /// The color of text on it, as alpha, red, green and blue. Null when the theme leaves it to Visual Studio.
    /// </summary>
    public uint? Foreground { get; init; }
}
