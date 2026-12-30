using System.Windows.Documents;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Leaves the hidden comments out of the text, with nothing where they were: their declarations carry the mark for them.
/// </summary>
internal sealed class HiddenDocumentationGenerator(FoldingManager comments) : VisualLineElementGenerator
{
    /// <inheritdoc/>
    public override int GetFirstInterestedOffset(int startOffset) =>
        HiddenAt(startOffset) is null
            ? comments.GetNextFoldedFoldingStart(startOffset)
            : startOffset;

    /// <inheritdoc/>
    public override VisualLineElement? ConstructElement(int offset) =>
        HiddenAt(offset) is { } hidden
            ? new HiddenLines(hidden.EndOffset - offset)
            : null;

    private FoldingSection? HiddenAt(int offset) =>
        comments
            .GetFoldingsContaining(offset)
            .FirstOrDefault(section => section.IsFolded && section.EndOffset > offset);

    /// <summary>
    /// The comment's lines as one character without a width.
    /// </summary>
    private sealed class HiddenLines(int documentLength) : VisualLineElement(1, documentLength)
    {
        // The end of the line is in front of the comment. Behind it is the end of the comment, where the caret has no business.
        public override bool HandlesLineBorders => true;

        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) => new TextHidden(1);

        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode)
        {
            var isAhead = direction == LogicalDirection.Forward
                ? visualColumn < VisualColumn
                : visualColumn > VisualColumn;

            return isAhead ? VisualColumn : -1;
        }

        public override bool IsWhitespace(int visualColumn) => true;
    }
}
