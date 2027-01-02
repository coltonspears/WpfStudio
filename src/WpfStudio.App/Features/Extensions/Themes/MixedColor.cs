namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// How a color is made from two others when a theme doesn't have it.
/// </summary>
/// <param name="Key">The color.</param>
/// <param name="From">The color it starts from.</param>
/// <param name="To">The color it goes toward.</param>
/// <param name="Share">How far it goes, from 0 to 1.</param>
internal sealed record MixedColor(string Key, string From, string To, double Share)
{
    /// <summary>
    /// Every color that is made this way. Each uses only colors that stand before it.
    /// </summary>
    public static IReadOnlyList<MixedColor> All { get; } =
    [
        new("WindowBrush", "SurfaceBrush", "SurfaceBrush", 0),
        new("RaisedBrush", "SurfaceBrush", "TextBrush", 0.05),
        new("HoverBrush", "SurfaceBrush", "TextBrush", 0.08),
        new("PressedBrush", "SurfaceBrush", "TextBrush", 0.13),
        new("BorderBrush", "SurfaceBrush", "TextBrush", 0.08),
        new("StrongBorderBrush", "SurfaceBrush", "TextBrush", 0.16),
        new("WindowFrameBrush", "WindowBrush", "TextBrush", 0.14),
        new("MutedBrush", "TextBrush", "SurfaceBrush", 0.35),
        new("SubtleBrush", "TextBrush", "SurfaceBrush", 0.5),
        new("AccentFillBrush", "AccentBrush", "AccentBrush", 0),
        new("AccentHoverBrush", "AccentFillBrush", "TextBrush", 0.15),
        new("AccentSoftBrush", "SurfaceBrush", "AccentBrush", 0.18),
        new("SelectionBrush", "SurfaceBrush", "AccentBrush", 0.25),
        new("InactiveSelectionBrush", "SurfaceBrush", "TextBrush", 0.1),
        new("CanvasBrush", "WindowBrush", "WindowBrush", 0),
        new("CanvasDotBrush", "WindowBrush", "TextBrush", 0.1),
        new("EditorLineBrush", "EditorBrush", "TextBrush", 0.04),
        new("EditorSelectionBrush", "EditorBrush", "AccentBrush", 0.3),
        new("GutterTextBrush", "TextBrush", "EditorBrush", 0.6),
        new("InlayHintBrush", "TextBrush", "EditorBrush", 0.4),
        new("InlayHintBackgroundBrush", "EditorBrush", "TextBrush", 0.06),
        new("BracketMatchBrush", "EditorBrush", "AccentBrush", 0.3),
        new("BracketMatchBorderBrush", "EditorBrush", "AccentBrush", 0.7),
        new("OccurrenceBrush", "EditorBrush", "TextBrush", 0.12),
        new("IndentGuideBrush", "EditorBrush", "TextBrush", 0.08),
        new("FoldMarkerBrush", "EditorBrush", "TextBrush", 0.3),
        new("FoldMarkerHotBrush", "EditorBrush", "TextBrush", 0.6),
        new("FoldPlaceholderBrush", "TextBrush", "EditorBrush", 0.3),
        new("FoldPlaceholderBackgroundBrush", "EditorBrush", "TextBrush", 0.06),
        new("FoldPlaceholderBorderBrush", "EditorBrush", "TextBrush", 0.15),
        new("SyntaxInterface", "SyntaxType", "SyntaxType", 0),
        new("SyntaxEnum", "SyntaxType", "SyntaxType", 0),
        new("SyntaxTypeParameter", "SyntaxType", "SyntaxType", 0),
        new("SyntaxMethod", "TextBrush", "TextBrush", 0),
        new("SyntaxMember", "TextBrush", "TextBrush", 0),
        new("SyntaxParameter", "TextBrush", "TextBrush", 0)
    ];
}
