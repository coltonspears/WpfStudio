using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls;

/// <summary>
/// A color of the theme for code, which changes with the theme.
/// </summary>
/// <param name="key">The resource that holds it.</param>
internal sealed class ResourceHighlightingBrush(string key) : HighlightingBrush
{
    /// <inheritdoc/>
    public override string ToString() => key;

    /// <inheritdoc/>
    public override Brush GetBrush(ITextRunConstructionContext context) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.SteelBlue;
}
