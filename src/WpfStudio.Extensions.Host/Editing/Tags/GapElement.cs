using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// An empty space in a line, which an extension fills with something of its own.
/// </summary>
/// <param name="tag">How large it is.</param>
/// <param name="length">How much of the text it stands for.</param>
internal sealed class GapElement(SpaceNegotiatingAdornmentTag tag, int length) : VisualLineElement(1, length)
{
    /// <summary>
    /// How large it is, and whose.
    /// </summary>
    public SpaceNegotiatingAdornmentTag Tag { get; } = tag;

    /// <inheritdoc/>
    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) => new GapRun(Tag, TextRunProperties);
}
