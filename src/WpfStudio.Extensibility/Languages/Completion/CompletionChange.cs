using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// What an entry of the list does to the text.
/// </summary>
/// <param name="Edits">The changes, the one that the caret follows first. Empty when the entry has changed the text already.</param>
public sealed record CompletionChange(IReadOnlyList<DocumentEdit> Edits)
{
    /// <summary>
    /// Whether the character that took the entry is not typed after it.
    /// </summary>
    public bool HasTypedCharacter { get; init; }
}
