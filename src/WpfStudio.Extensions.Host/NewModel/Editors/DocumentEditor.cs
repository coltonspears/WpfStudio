using Microsoft.VisualStudio.Extensibility.Editor;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Notes the changes that an extension wants to make to a text.
/// </summary>
/// <param name="batch">Takes the changes.</param>
/// <param name="document">The text.</param>
internal sealed class DocumentEditor(EditBatch batch, DocumentText document) : ITextDocumentEditor
{
    /// <inheritdoc/>
    public ITextDocumentSnapshot Document => document;

    /// <inheritdoc/>
    public void Insert(int position, string text) => batch.Add(new TextRange(document, position, 0), text);

    /// <inheritdoc/>
    public void Delete(TextRange range) => batch.Add(range, "");

    /// <inheritdoc/>
    public void Replace(TextRange replaceRange, string replaceWith) => batch.Add(replaceRange, replaceWith);
}
