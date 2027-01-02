using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// The colours of the headings above columns.
/// </summary>
public static class HeaderColors
{
    public static readonly Guid Category = new("4997f547-1379-456e-b985-2f413cdfa536");

    public static ThemeResourceKey DefaultBrushKey { get; } = new(Category, "Default", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DefaultColorKey { get; } = new(Category, "Default", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DefaultTextBrushKey { get; } = new(Category, "Default", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey DefaultTextColorKey { get; } = new(Category, "Default", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey GlyphBrushKey { get; } = new(Category, "Glyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey GlyphColorKey { get; } = new(Category, "Glyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey MouseDownBrushKey { get; } = new(Category, "MouseDown", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey MouseDownColorKey { get; } = new(Category, "MouseDown", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey MouseDownGlyphBrushKey { get; } = new(Category, "MouseDownGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey MouseDownGlyphColorKey { get; } = new(Category, "MouseDownGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey MouseDownTextBrushKey { get; } = new(Category, "MouseDown", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey MouseDownTextColorKey { get; } = new(Category, "MouseDown", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey MouseOverBrushKey { get; } = new(Category, "MouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey MouseOverColorKey { get; } = new(Category, "MouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey MouseOverGlyphBrushKey { get; } = new(Category, "MouseOverGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey MouseOverGlyphColorKey { get; } = new(Category, "MouseOverGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey MouseOverTextBrushKey { get; } = new(Category, "MouseOver", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey MouseOverTextColorKey { get; } = new(Category, "MouseOver", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey SeparatorLineBrushKey { get; } = new(Category, "SeparatorLine", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SeparatorLineColorKey { get; } = new(Category, "SeparatorLine", ThemeResourceKeyType.BackgroundColor);
}
