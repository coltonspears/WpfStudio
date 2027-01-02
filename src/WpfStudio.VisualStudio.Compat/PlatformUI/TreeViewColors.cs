using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// The colours of trees.
/// </summary>
public static class TreeViewColors
{
    public static readonly Guid Category = new("92ecf08e-8b13-4cf4-99e9-ae2692382185");

    public static ThemeResourceKey BackgroundBrushKey { get; } = new(Category, "Background", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey BackgroundColorKey { get; } = new(Category, "Background", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey BackgroundTextBrushKey { get; } = new(Category, "Background", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey BackgroundTextColorKey { get; } = new(Category, "Background", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey DragDropInsertionArrowBorderBrushKey { get; } = new(Category, "DragDropInsertionArrowBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DragDropInsertionArrowBorderColorKey { get; } = new(Category, "DragDropInsertionArrowBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DragDropInsertionArrowBrushKey { get; } = new(Category, "DragDropInsertionArrow", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DragDropInsertionArrowColorKey { get; } = new(Category, "DragDropInsertionArrow", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DragOverItemBrushKey { get; } = new(Category, "DragOverItem", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DragOverItemColorKey { get; } = new(Category, "DragOverItem", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DragOverItemGlyphBrushKey { get; } = new(Category, "DragOverItemGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DragOverItemGlyphColorKey { get; } = new(Category, "DragOverItemGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DragOverItemGlyphMouseOverBrushKey { get; } = new(Category, "DragOverItemGlyphMouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey DragOverItemGlyphMouseOverColorKey { get; } = new(Category, "DragOverItemGlyphMouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey DragOverItemTextBrushKey { get; } = new(Category, "DragOverItem", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey DragOverItemTextColorKey { get; } = new(Category, "DragOverItem", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey FocusVisualBorderBrushKey { get; } = new(Category, "FocusVisualBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey FocusVisualBorderColorKey { get; } = new(Category, "FocusVisualBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey GlyphBrushKey { get; } = new(Category, "Glyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey GlyphColorKey { get; } = new(Category, "Glyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey GlyphMouseOverBrushKey { get; } = new(Category, "GlyphMouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey GlyphMouseOverColorKey { get; } = new(Category, "GlyphMouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey HighlightedSpanBrushKey { get; } = new(Category, "HighlightedSpan", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey HighlightedSpanColorKey { get; } = new(Category, "HighlightedSpan", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey HighlightedSpanTextBrushKey { get; } = new(Category, "HighlightedSpan", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey HighlightedSpanTextColorKey { get; } = new(Category, "HighlightedSpan", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ItemAdornmentTextBrushKey { get; } = new(Category, "ItemAdornmentText", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ItemAdornmentTextColorKey { get; } = new(Category, "ItemAdornmentText", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemActiveBrushKey { get; } = new(Category, "SelectedItemActive", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemActiveColorKey { get; } = new(Category, "SelectedItemActive", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemActiveGlyphBrushKey { get; } = new(Category, "SelectedItemActiveGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemActiveGlyphColorKey { get; } = new(Category, "SelectedItemActiveGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemActiveGlyphMouseOverBrushKey { get; } = new(Category, "SelectedItemActiveGlyphMouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemActiveGlyphMouseOverColorKey { get; } = new(Category, "SelectedItemActiveGlyphMouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemActiveTextBrushKey { get; } = new(Category, "SelectedItemActive", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey SelectedItemActiveTextColorKey { get; } = new(Category, "SelectedItemActive", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey SelectedItemInactiveBrushKey { get; } = new(Category, "SelectedItemInactive", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemInactiveColorKey { get; } = new(Category, "SelectedItemInactive", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemInactiveGlyphBrushKey { get; } = new(Category, "SelectedItemInactiveGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemInactiveGlyphColorKey { get; } = new(Category, "SelectedItemInactiveGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemInactiveGlyphMouseOverBrushKey { get; } = new(Category, "SelectedItemInactiveGlyphMouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey SelectedItemInactiveGlyphMouseOverColorKey { get; } = new(Category, "SelectedItemInactiveGlyphMouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey SelectedItemInactiveTextBrushKey { get; } = new(Category, "SelectedItemInactive", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey SelectedItemInactiveTextColorKey { get; } = new(Category, "SelectedItemInactive", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ValidationSquigglesBrushKey { get; } = new(Category, "ValidationSquiggles", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ValidationSquigglesColorKey { get; } = new(Category, "ValidationSquiggles", ThemeResourceKeyType.BackgroundColor);
}
