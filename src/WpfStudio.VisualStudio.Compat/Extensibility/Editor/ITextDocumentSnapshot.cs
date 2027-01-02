namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// The text of a file as it was at one moment.
/// </summary>
public interface ITextDocumentSnapshot : IEditable<ITextDocumentEditor>
{
    Uri Uri { get; }

    bool IsDirty { get; }

    int Length { get; }

    TextRange Text { get; }

    IReadOnlyList<ITextDocumentSnapshotLine> Lines { get; }

    char this[int index] { get; }

    ITextDocumentSnapshotLine GetLineFromPosition(int position);

    int GetLineNumberFromPosition(int position);

    TextPosition TranslatePositionTo(TextPosition position, TextPositionTrackingMode trackingMode);

    TextRange TranslateRangeTo(TextRange range, TextRangeTrackingMode trackingMode);
}
