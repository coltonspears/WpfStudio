using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Draws an editor's text without ligatures while it is among the editor's line transformers.
/// </summary>
internal sealed class PlainTextTransformer : IVisualLineTransformer
{
    private readonly PlainTypography _typography = new();

    /// <inheritdoc/>
    public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements)
    {
        foreach (var element in elements)
        {
            element.TextRunProperties.SetTypographyProperties(_typography);
        }
    }
}
