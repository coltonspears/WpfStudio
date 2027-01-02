namespace WpfStudio.Extensions.Host.Editing.Formats;

/// <summary>
/// The colours of WpfStudio's theme for something in the editor.
/// </summary>
/// <param name="Name">Visual Studio's name for it.</param>
/// <param name="Foreground">The theme's name for the colour of its text or line, if it has one.</param>
/// <param name="Background">The theme's name for the colour behind it, if it has one.</param>
internal sealed record ThemeFormat(string Name, string? Foreground, string? Background = null);
