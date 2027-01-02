namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Changes a text.
/// </summary>
public interface ITextDocumentEditor
{
    ITextDocumentSnapshot Document { get; }

    void Insert(int position, string text);

    void Delete(TextRange range);

    void Replace(TextRange replaceRange, string replaceWith);
}
