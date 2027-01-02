using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// The colours of the bars with a message above a window.
/// </summary>
public static class InfoBarColors
{
    // WpfStudio's own id. The documentation doesn't show Visual Studio's.
    public static readonly Guid Category = new("5b0a4d3e-6a0c-4d5f-9a55-1f2f0d6c2a04");

    public static ThemeResourceKey ButtonBorderBrushKey { get; } = new(Category, "InfoBarButtonBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonBorderColorKey { get; } = new(Category, "InfoBarButtonBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonBrushKey { get; } = new(Category, "InfoBarButton", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonColorKey { get; } = new(Category, "InfoBarButton", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonDisabledBorderBrushKey { get; } = new(Category, "InfoBarButtonDisabledBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonDisabledBorderColorKey { get; } = new(Category, "InfoBarButtonDisabledBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonDisabledBrushKey { get; } = new(Category, "InfoBarButtonDisabled", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonDisabledColorKey { get; } = new(Category, "InfoBarButtonDisabled", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonDisabledTextBrushKey { get; } = new(Category, "InfoBarButtonDisabled", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey ButtonDisabledTextColorKey { get; } = new(Category, "InfoBarButtonDisabled", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ButtonFocusBorderBrushKey { get; } = new(Category, "InfoBarButtonFocusBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonFocusBorderColorKey { get; } = new(Category, "InfoBarButtonFocusBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonFocusBrushKey { get; } = new(Category, "InfoBarButtonFocus", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonFocusColorKey { get; } = new(Category, "InfoBarButtonFocus", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonFocusTextBrushKey { get; } = new(Category, "InfoBarButtonFocus", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey ButtonFocusTextColorKey { get; } = new(Category, "InfoBarButtonFocus", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ButtonMouseDownBorderBrushKey { get; } = new(Category, "InfoBarButtonMouseDownBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonMouseDownBorderColorKey { get; } = new(Category, "InfoBarButtonMouseDownBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonMouseDownBrushKey { get; } = new(Category, "InfoBarButtonMouseDown", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonMouseDownColorKey { get; } = new(Category, "InfoBarButtonMouseDown", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonMouseDownTextBrushKey { get; } = new(Category, "InfoBarButtonMouseDown", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey ButtonMouseDownTextColorKey { get; } = new(Category, "InfoBarButtonMouseDown", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ButtonMouseOverBorderBrushKey { get; } = new(Category, "InfoBarButtonMouseOverBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonMouseOverBorderColorKey { get; } = new(Category, "InfoBarButtonMouseOverBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonMouseOverBrushKey { get; } = new(Category, "InfoBarButtonMouseOver", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey ButtonMouseOverColorKey { get; } = new(Category, "InfoBarButtonMouseOver", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey ButtonMouseOverTextBrushKey { get; } = new(Category, "InfoBarButtonMouseOver", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey ButtonMouseOverTextColorKey { get; } = new(Category, "InfoBarButtonMouseOver", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey ButtonTextBrushKey { get; } = new(Category, "InfoBarButton", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey ButtonTextColorKey { get; } = new(Category, "InfoBarButton", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey CloseButtonBorderBrushKey { get; } = new(Category, "InfoBarCloseButtonBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonBorderColorKey { get; } = new(Category, "InfoBarCloseButtonBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonBrushKey { get; } = new(Category, "InfoBarCloseButton", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonColorKey { get; } = new(Category, "InfoBarCloseButton", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonDownBorderBrushKey { get; } = new(Category, "InfoBarCloseButtonDownBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonDownBorderColorKey { get; } = new(Category, "InfoBarCloseButtonDownBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonDownBrushKey { get; } = new(Category, "InfoBarCloseButtonDown", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonDownColorKey { get; } = new(Category, "InfoBarCloseButtonDown", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonDownGlyphBrushKey { get; } = new(Category, "InfoBarCloseButtonDownGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonDownGlyphColorKey { get; } = new(Category, "InfoBarCloseButtonDownGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonGlyphBrushKey { get; } = new(Category, "InfoBarCloseButtonGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonGlyphColorKey { get; } = new(Category, "InfoBarCloseButtonGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonHoverBorderBrushKey { get; } = new(Category, "InfoBarCloseButtonHoverBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonHoverBorderColorKey { get; } = new(Category, "InfoBarCloseButtonHoverBorder", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonHoverBrushKey { get; } = new(Category, "InfoBarCloseButtonHover", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonHoverColorKey { get; } = new(Category, "InfoBarCloseButtonHover", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey CloseButtonHoverGlyphBrushKey { get; } = new(Category, "InfoBarCloseButtonHoverGlyph", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey CloseButtonHoverGlyphColorKey { get; } = new(Category, "InfoBarCloseButtonHoverGlyph", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey HyperlinkMouseDownTextBrushKey { get; } = new(Category, "InfoBarHyperlinkMouseDownText", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey HyperlinkMouseDownTextColorKey { get; } = new(Category, "InfoBarHyperlinkMouseDownText", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey HyperlinkMouseOverTextBrushKey { get; } = new(Category, "InfoBarHyperlinkMouseOverText", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey HyperlinkMouseOverTextColorKey { get; } = new(Category, "InfoBarHyperlinkMouseOverText", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey HyperlinkTextBrushKey { get; } = new(Category, "InfoBarHyperlinkText", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey HyperlinkTextColorKey { get; } = new(Category, "InfoBarHyperlinkText", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey InfoBarBackgroundBrushKey { get; } = new(Category, "InfoBarBackground", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey InfoBarBackgroundColorKey { get; } = new(Category, "InfoBarBackground", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey InfoBarBackgroundTextBrushKey { get; } = new(Category, "InfoBarInfoBarBackground", ThemeResourceKeyType.ForegroundBrush);
    public static ThemeResourceKey InfoBarBackgroundTextColorKey { get; } = new(Category, "InfoBarInfoBarBackground", ThemeResourceKeyType.ForegroundColor);
    public static ThemeResourceKey InfoBarBorderBrushKey { get; } = new(Category, "InfoBarBorder", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey InfoBarBorderColorKey { get; } = new(Category, "InfoBarBorder", ThemeResourceKeyType.BackgroundColor);
}
