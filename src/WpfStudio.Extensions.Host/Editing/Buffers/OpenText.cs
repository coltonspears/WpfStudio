using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// The text in an editor, as WpfStudio has it and as extensions see it. All editors of a file share it.
/// </summary>
internal sealed class OpenText : ITextViewModel, ITextDataModel
{
    /// <summary>
    /// Brings both together.
    /// </summary>
    /// <param name="file">The open file, or what stands for it when an extension has made the text.</param>
    /// <param name="document">The text that WpfStudio edits.</param>
    /// <param name="buffer">The text that extensions see.</param>
    /// <param name="textFile">The file as extensions see it. Null if there is none.</param>
    public OpenText(IIdeDocument file, TextDocument document, ITextBuffer buffer, TextFile? textFile)
    {
        File = file;
        Document = document;
        Buffer = buffer;
        TextFile = textFile;
        Link = new BufferLink(document, buffer);
        buffer.ContentTypeChanged += (_, change) => ContentTypeChanged?.Invoke(this, new TextDataModelContentTypeChangedEventArgs(change.BeforeContentType, change.AfterContentType));
    }

    /// <inheritdoc/>
    public event EventHandler<TextDataModelContentTypeChangedEventArgs>? ContentTypeChanged;

    /// <summary>
    /// The open file.
    /// </summary>
    public IIdeDocument File { get; }

    /// <summary>
    /// The text that WpfStudio edits.
    /// </summary>
    public TextDocument Document { get; }

    /// <summary>
    /// The text that extensions see.
    /// </summary>
    public ITextBuffer Buffer { get; }

    /// <summary>
    /// The file as extensions see it. Null if an extension has made the text.
    /// </summary>
    public TextFile? TextFile { get; }

    /// <summary>
    /// The editors that show it, the oldest first.
    /// </summary>
    public IList<TextEditor> Editors { get; } = [];

    /// <summary>
    /// Keeps the two the same.
    /// </summary>
    public BufferLink Link { get; }

    /// <inheritdoc/>
    public PropertyCollection Properties { get; } = new();

    /// <inheritdoc/>
    public IContentType ContentType => Buffer.ContentType;

    /// <inheritdoc/>
    public ITextDataModel DataModel => this;

    /// <inheritdoc/>
    public ITextBuffer DocumentBuffer => Buffer;

    /// <inheritdoc/>
    public ITextBuffer DataBuffer => Buffer;

    /// <inheritdoc/>
    public ITextBuffer EditBuffer => Buffer;

    /// <inheritdoc/>
    public ITextBuffer VisualBuffer => Buffer;

    /// <inheritdoc/>
    public bool IsPointInVisualBuffer(SnapshotPoint editBufferPoint, PositionAffinity affinity) => true;

    /// <inheritdoc/>
    public SnapshotPoint GetNearestPointInVisualBuffer(SnapshotPoint editBufferPoint) => editBufferPoint;

    /// <inheritdoc/>
    public SnapshotPoint GetNearestPointInVisualSnapshot(SnapshotPoint editBufferPoint, ITextSnapshot targetVisualSnapshot, PointTrackingMode trackingMode) =>
        editBufferPoint.TranslateTo(targetVisualSnapshot, trackingMode);

    /// <inheritdoc/>
    public void Dispose()
    {
        // The text lives as long as the document, which other editors may still show.
    }
}
