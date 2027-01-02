namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// An open text file. Every member is called on the UI thread.
/// </summary>
public interface IIdeDocument
{
    /// <summary>
    /// The file.
    /// </summary>
    string Path { get; }

    /// <summary>
    /// The language, such as C#.
    /// </summary>
    string Language { get; }

    /// <summary>
    /// Whether there are changes that aren't saved.
    /// </summary>
    bool IsDirty { get; }

    /// <summary>
    /// Whether the text can't be changed.
    /// </summary>
    bool IsReadOnly { get; }

    /// <summary>
    /// The text, with the changes that aren't saved.
    /// </summary>
    string Text { get; }

    /// <summary>
    /// The place of the caret.
    /// </summary>
    int Caret { get; }

    /// <summary>
    /// Where the selection begins.
    /// </summary>
    int SelectionStart { get; }

    /// <summary>
    /// How much is selected.
    /// </summary>
    int SelectionLength { get; }

    /// <summary>
    /// The number of spaces that a tab stands for.
    /// </summary>
    int TabSize { get; }

    /// <summary>
    /// What the <c>.editorconfig</c> files above it say about it, by the name of the setting.
    /// </summary>
    IReadOnlyDictionary<string, string> Conventions { get; }

    /// <summary>
    /// Changes the text as one step that can be undone.
    /// </summary>
    /// <param name="edits">The changes. Their places are those of the text before any of them.</param>
    void Edit(IReadOnlyList<DocumentEdit> edits);

    /// <summary>
    /// Selects text and brings it into view.
    /// </summary>
    /// <param name="start">Where the selection begins.</param>
    /// <param name="length">How much is selected. 0 only moves the caret.</param>
    void Select(int start, int length);
}
