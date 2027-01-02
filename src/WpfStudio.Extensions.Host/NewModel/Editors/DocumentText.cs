using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensions.Host.Editing.Buffers;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// The text of a file as it was at one moment.
/// </summary>
internal sealed class DocumentText : ITextDocumentSnapshot
{
    // Places in a text are compared by their text, so each moment has one object only.
    private static readonly ConditionalWeakTable<ITextSnapshot, DocumentText> s_known = [];

    private readonly Lazy<DocumentLines> _lines;

    private DocumentText(OpenText file, ITextSnapshot snapshot)
    {
        File = file;
        Snapshot = snapshot;
        Uri = new Uri(file.File.Path);
        IsDirty = file.File.IsDirty;
        _lines = new Lazy<DocumentLines>(() => new DocumentLines(this));
    }

    /// <summary>
    /// The open file.
    /// </summary>
    public OpenText File { get; }

    /// <summary>
    /// The text as the editor keeps it.
    /// </summary>
    public ITextSnapshot Snapshot { get; }

    /// <inheritdoc/>
    public Uri Uri { get; }

    /// <inheritdoc/>
    public bool IsDirty { get; }

    /// <inheritdoc/>
    public int Length => Snapshot.Length;

    /// <inheritdoc/>
    public TextRange Text => new(this, 0, Length);

    /// <inheritdoc/>
    public IReadOnlyList<ITextDocumentSnapshotLine> Lines => _lines.Value;

    /// <inheritdoc/>
    public char this[int index] => Snapshot[index];

    /// <summary>
    /// The text of a file now.
    /// </summary>
    /// <param name="file">The open file.</param>
    public static DocumentText Of(OpenText file) => Of(file, file.Buffer.CurrentSnapshot);

    /// <summary>
    /// The text of a file at another moment.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <param name="snapshot">The moment.</param>
    public static DocumentText Of(OpenText file, ITextSnapshot snapshot) => s_known.GetValue(snapshot, key => new DocumentText(file, key));

    /// <inheritdoc/>
    public ITextDocumentSnapshotLine GetLineFromPosition(int position) => new DocumentLine(this, Snapshot.GetLineFromPosition(position));

    /// <inheritdoc/>
    public int GetLineNumberFromPosition(int position) => Snapshot.GetLineNumberFromPosition(position);

    /// <inheritdoc/>
    public TextPosition TranslatePositionTo(TextPosition position, TextPositionTrackingMode trackingMode)
    {
        var mode = trackingMode == TextPositionTrackingMode.Backward ? PointTrackingMode.Negative : PointTrackingMode.Positive;

        return new TextPosition(this, new SnapshotPoint(SnapshotOf(position.Document), position.Offset).TranslateTo(Snapshot, mode));
    }

    /// <inheritdoc/>
    public TextRange TranslateRangeTo(TextRange range, TextRangeTrackingMode trackingMode)
    {
        var moved = new SnapshotSpan(SnapshotOf(range.Document), range.Start.Offset, range.Length).TranslateTo(Snapshot, trackingMode switch
        {
            TextRangeTrackingMode.EdgeInclusive => SpanTrackingMode.EdgeInclusive,
            TextRangeTrackingMode.EdgePositive  => SpanTrackingMode.EdgePositive,
            TextRangeTrackingMode.EdgeNegative  => SpanTrackingMode.EdgeNegative,
            _                                   => SpanTrackingMode.EdgeExclusive
        });

        return new TextRange(this, moved.Start, moved.Length);
    }

    /// <inheritdoc/>
    public ITextDocumentEditor AsEditable(IEditBatch batch) => new DocumentEditor((EditBatch)batch, this);

    private static ITextSnapshot SnapshotOf(ITextDocumentSnapshot document) => ((DocumentText)document).Snapshot;
}
