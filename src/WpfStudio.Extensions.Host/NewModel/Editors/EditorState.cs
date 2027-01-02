using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensions.Host.Editing.Views;
using Selection = Microsoft.VisualStudio.Extensibility.Editor.Selection;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// An editor as it was at one moment.
/// </summary>
internal sealed class EditorState : ITextViewSnapshot
{
    /// <summary>
    /// Notes the editor as it is. It is called on the UI thread.
    /// </summary>
    /// <param name="view">The editor.</param>
    public EditorState(EditorView view)
        : this(view, view.TextSnapshot)
    {
    }

    private EditorState(EditorView view, ITextSnapshot snapshot)
    {
        View = view;
        Text = DocumentText.Of(view.Text, snapshot);
        Selection = new Selection(PositionOf(view.Selection.AnchorPoint.Position), PositionOf(view.Selection.ActivePoint.Position), PositionOf(view.Caret.Position.BufferPosition));
    }

    /// <summary>
    /// The editor itself.
    /// </summary>
    public EditorView View { get; }

    /// <summary>
    /// Its text.
    /// </summary>
    public DocumentText Text { get; }

    /// <inheritdoc/>
    public ITextDocumentSnapshot Document => Text;

    /// <inheritdoc/>
    public Selection Selection { get; }

    /// <inheritdoc/>
    public IReadOnlyList<Selection> Selections => [Selection];

    /// <inheritdoc/>
    public string FilePath => View.Text.File.Path;

    /// <inheritdoc/>
    public Uri Uri => Text.Uri;

    /// <inheritdoc/>
    public ITextViewEditor AsEditable(IEditBatch batch) => new ViewEditor((EditBatch)batch, this);

    /// <inheritdoc/>
    public void Dispose()
    {
        // It holds nothing that has to be given back.
    }

    private TextPosition PositionOf(SnapshotPoint point) => new(Text, point.TranslateTo(Text.Snapshot, PointTrackingMode.Positive));
}
