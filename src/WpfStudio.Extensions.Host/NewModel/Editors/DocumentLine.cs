using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Text;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// A line of a text.
/// </summary>
/// <param name="text">The text.</param>
/// <param name="line">The line as the editor keeps it.</param>
internal sealed class DocumentLine(DocumentText text, ITextSnapshotLine line) : ITextDocumentSnapshotLine
{
    /// <inheritdoc/>
    public ITextDocumentSnapshot Document => text;

    /// <inheritdoc/>
    public int LineNumber => line.LineNumber;

    /// <inheritdoc/>
    public TextRange Text => new(text, line.Start, line.Length);

    /// <inheritdoc/>
    public TextRange TextIncludingLineBreak => new(text, line.Start, line.LengthIncludingLineBreak);

    /// <inheritdoc/>
    public int LineBreakLength => line.LineBreakLength;

    /// <inheritdoc/>
    public string GetLineBreakText() => line.GetLineBreakText();
}
