using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Features.EditorFonts;

/// <summary>
/// Text without ligatures: every character is drawn as itself. Coding fonts make theirs with contextual alternates.
/// </summary>
internal sealed class PlainTypography : DefaultTextRunTypographyProperties
{
    /// <inheritdoc/>
    public override bool StandardLigatures => false;

    /// <inheritdoc/>
    public override bool ContextualLigatures => false;

    /// <inheritdoc/>
    public override bool ContextualAlternates => false;
}
