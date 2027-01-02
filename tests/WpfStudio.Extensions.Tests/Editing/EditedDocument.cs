using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// A file that is open in an editor.
/// </summary>
/// <param name="path">The file.</param>
/// <param name="editor">The editor.</param>
internal sealed class EditedDocument(string path, TextEditor editor) : IIdeDocument
{
    /// <inheritdoc/>
    public string Path => path;

    /// <inheritdoc/>
    public string Language => "C#";

    /// <inheritdoc/>
    public bool IsDirty => editor.IsModified;

    /// <inheritdoc/>
    public bool IsReadOnly => editor.IsReadOnly;

    /// <inheritdoc/>
    public string Text => editor.Document.Text;

    /// <inheritdoc/>
    public int Caret => editor.CaretOffset;

    /// <inheritdoc/>
    public int SelectionStart => editor.SelectionStart;

    /// <inheritdoc/>
    public int SelectionLength => editor.SelectionLength;

    /// <inheritdoc/>
    public int TabSize => editor.Options.IndentationSize;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Conventions { get; set; } = new Dictionary<string, string>();

    /// <inheritdoc/>
    public void Edit(IReadOnlyList<DocumentEdit> edits)
    {
        using (editor.Document.RunUpdate())
        {
            foreach (var edit in edits.OrderByDescending(edit => edit.Start))
            {
                editor.Document.Replace(edit.Start, edit.Length, edit.Text);
            }
        }
    }

    /// <inheritdoc/>
    public void Select(int start, int length) => editor.Select(start, length);
}
