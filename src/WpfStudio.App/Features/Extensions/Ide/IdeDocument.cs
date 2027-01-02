using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// An open editor, for extensions.
/// </summary>
/// <param name="editor">The editor.</param>
public sealed class IdeDocument(EditorViewModel editor) : IIdeDocument
{
    /// <summary>
    /// The editor.
    /// </summary>
    public EditorViewModel Editor { get; } = editor;

    /// <inheritdoc/>
    public string Path => Editor.State.Path;

    /// <inheritdoc/>
    public string Language => Editor.LanguageLabel;

    /// <inheritdoc/>
    public bool IsDirty => Editor.State.IsDirty;

    /// <inheritdoc/>
    public bool IsReadOnly => Editor.IsReadOnly;

    /// <inheritdoc/>
    public string Text => Editor.State.Content;

    /// <inheritdoc/>
    public int Caret => Math.Min(Editor.State.CaretOffset, Text.Length);

    /// <inheritdoc/>
    public int SelectionStart => Editor.SelectionLength > 0 ? Math.Min(Editor.SelectionStart, Text.Length) : Caret;

    /// <inheritdoc/>
    public int SelectionLength => Math.Min(Editor.SelectionLength, Text.Length - SelectionStart);

    /// <inheritdoc/>
    public int TabSize => Editor.Indentation.Size;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Conventions => Editor.EditorConfig.Values.ToDictionary(
        setting => setting.Key,
        setting => setting.Value.Value,
        StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public void Edit(IReadOnlyList<DocumentEdit> edits)
    {
        if (!IsReadOnly)
        {
            Editor.ApplySteps([[.. edits.OrderBy(edit => edit.Start).Select(edit => new TextReplacement(edit.Start, edit.Length, edit.Text))]]);
        }
    }

    /// <inheritdoc/>
    public void Select(int start, int length)
    {
        if (length == 0)
        {
            Editor.Navigate(start);

            return;
        }

        Editor.RestoreSelection(start + length, start, length);
    }
}
