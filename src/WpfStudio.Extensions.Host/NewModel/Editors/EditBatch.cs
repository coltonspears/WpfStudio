using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Text;
using Selection = Microsoft.VisualStudio.Extensibility.Editor.Selection;
using TextEdit = Microsoft.VisualStudio.Extensibility.Editor.TextEdit;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Changes that an extension makes together. They are noted first and made later, on the UI thread.
/// </summary>
internal sealed class EditBatch : IEditBatch
{
    private readonly List<TextEdit> _edits = [];
    private readonly Dictionary<EditorState, IReadOnlyList<Selection>> _selections = [];

    /// <summary>
    /// Notes a change.
    /// </summary>
    /// <param name="range">What is replaced.</param>
    /// <param name="text">The new text.</param>
    public void Add(TextRange range, string text) => _edits.Add(new TextEdit(range, text));

    /// <summary>
    /// Notes what is to be selected.
    /// </summary>
    /// <param name="state">The editor.</param>
    /// <param name="selections">The places.</param>
    public void Select(EditorState state, IReadOnlyList<Selection> selections) => _selections[state] = selections;

    /// <summary>
    /// Makes the changes. Places move along with what was typed since the extension looked.
    /// </summary>
    /// <returns>False when a part of a text is protected. Nothing of that file has changed then.</returns>
    public bool Apply()
    {
        foreach (var file in _edits.GroupBy(edit => ((DocumentText)edit.Range.Document).File))
        {
            var now = DocumentText.Of(file.Key);
            using var change = file.Key.Buffer.CreateEdit();
            foreach (var edit in file)
            {
                var range = edit.Range.TranslateTo(now, TextRangeTrackingMode.EdgeExclusive);
                if (!change.Replace(range.Start.Offset, range.Length, edit.Text))
                {
                    return false;
                }
            }

            change.Apply();
        }

        foreach (var (state, selections) in _selections)
        {
            Select(state, selections.FirstOrDefault());
        }

        return true;
    }

    private static void Select(EditorState state, Selection selection)
    {
        if (selection == Selection.Invalid)
        {
            return;
        }

        // What is selected and replaced at once stays selected as a whole.
        var now = state.View.TextSnapshot;
        var start = Math.Min(selection.AnchorPosition.Offset, selection.ActivePosition.Offset);
        var isEmpty = selection.AnchorPosition.Offset == selection.ActivePosition.Offset;
        state.View.Selection.Select(new VirtualSnapshotPoint(PointOf(selection.AnchorPosition)), new VirtualSnapshotPoint(PointOf(selection.ActivePosition)));
        state.View.Caret.MoveTo(PointOf(selection.InsertionPosition));

        SnapshotPoint PointOf(TextPosition position)
        {
            var mode = position.Offset == start && !isEmpty ? PointTrackingMode.Negative : PointTrackingMode.Positive;

            return new SnapshotPoint(((DocumentText)position.Document).Snapshot, position.Offset).TranslateTo(now, mode);
        }
    }
}
