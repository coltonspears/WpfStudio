using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// A text that an extension has made and that belongs to no file.
/// </summary>
/// <param name="buffer">The text as the extension knows it.</param>
internal sealed class GuestText(ITextBuffer buffer) : IIdeDocument
{
    private const int UsualTabSize = 4;

    private ITextSnapshot? _read;
    private string _text = "";

    /// <summary>
    /// The text as the extension knows it.
    /// </summary>
    public ITextBuffer Buffer => buffer;

    /// <summary>
    /// The editors that show it, the oldest first.
    /// </summary>
    public IList<EditorView> Views { get; } = [];

    /// <inheritdoc/>
    public string Path => "";

    /// <inheritdoc/>
    public string Language => "";

    /// <inheritdoc/>
    public bool IsDirty => false;

    /// <inheritdoc/>
    public bool IsReadOnly
    {
        get;
        set
        {
            field = value;
            foreach (var view in Views)
            {
                view.Options.SetOptionValue(DefaultTextViewOptions.ViewProhibitUserInputId, value);
            }
        }
    }

    /// <inheritdoc/>
    public string Text
    {
        get
        {
            // Whoever counts in lines asks for the same text again and again, and knows it by its reference.
            var snapshot = buffer.CurrentSnapshot;
            if (!ReferenceEquals(snapshot, _read))
            {
                _read = snapshot;
                _text = snapshot.GetText();
            }

            return _text;
        }
    }

    /// <inheritdoc/>
    public int Caret => First?.Editor.CaretOffset ?? 0;

    /// <inheritdoc/>
    public int SelectionStart => First?.Editor.SelectionStart ?? 0;

    /// <inheritdoc/>
    public int SelectionLength => First?.Editor.SelectionLength ?? 0;

    /// <inheritdoc/>
    public int TabSize => First?.Editor.Options.IndentationSize ?? UsualTabSize;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Conventions { get; } = new Dictionary<string, string>();

    private EditorView? First => Views.FirstOrDefault();

    /// <inheritdoc/>
    public void Edit(IReadOnlyList<DocumentEdit> edits)
    {
        using var change = buffer.CreateEdit();
        foreach (var edit in edits)
        {
            change.Replace(edit.Start, edit.Length, edit.Text);
        }

        change.Apply();
    }

    /// <inheritdoc/>
    public void Select(int start, int length)
    {
        if (First?.Editor is { } editor)
        {
            editor.Select(start, length);
            editor.TextArea.Caret.BringCaretToView();
        }
    }
}
