using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Services;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// A color theme of an extension, to choose from.
/// </summary>
/// <param name="palette">The theme.</param>
public sealed partial class ExtensionThemeViewModel(Palette palette) : ObservableObject
{
    /// <summary>
    /// Its name.
    /// </summary>
    public string Name { get; } = palette.Name;

    /// <summary>
    /// The color of editors.
    /// </summary>
    public Brush Background { get; } = BrushOf(palette.Editor);

    /// <summary>
    /// The color of borders.
    /// </summary>
    public Brush Border { get; } = BrushOf(palette.StrongBorder);

    /// <summary>
    /// A few of its colors, for a small picture of it.
    /// </summary>
    public IReadOnlyList<Brush> Samples { get; } =
    [
        BrushOf(palette.Text),
        BrushOf(palette.Colors["SyntaxKeyword"]),
        BrushOf(palette.Colors["SyntaxString"]),
        BrushOf(palette.Colors["SyntaxType"]),
        BrushOf(palette.Colors["SyntaxComment"]),
        BrushOf(palette.Accent)
    ];

    /// <summary>
    /// Whether the window has it now.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    private static SolidColorBrush BrushOf(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();

        return brush;
    }
}
