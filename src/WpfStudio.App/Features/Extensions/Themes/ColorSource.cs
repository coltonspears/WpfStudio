using WpfStudio.Extensions.Themes;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// Where a color of WpfStudio comes from in a theme of Visual Studio.
/// </summary>
/// <param name="Key">The color of WpfStudio.</param>
/// <param name="Category">How the category in Visual Studio's theme starts.</param>
/// <param name="Name">The color's name there.</param>
/// <param name="Part">Which of the two colors under that name.</param>
internal sealed record ColorSource(string Key, string Category, string Name, ColorPart Part)
{
    /// <summary>
    /// The value that a theme has for it, as alpha, red, green and blue. Null when it has none that shows.
    /// </summary>
    /// <param name="theme">The theme.</param>
    public uint? ValueIn(ExtensionTheme theme) => theme.Colors
        .Where(color => color.Name.Equals(Name, StringComparison.OrdinalIgnoreCase) && color.Category.StartsWith(Category, StringComparison.OrdinalIgnoreCase))
        .Select(color => Part == ColorPart.Background ? color.Background : color.Foreground)
        .FirstOrDefault(value => value >> 24 > 0);
}
