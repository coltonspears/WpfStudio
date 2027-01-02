using WpfStudio.Contracts;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// What an accepted entry of the list does to the text.
/// </summary>
/// <param name="Version">The version of the text that the edits are for. Null when it doesn't matter.</param>
/// <param name="Edits">The edits, the one that the caret follows first.</param>
/// <param name="HasTypedCharacter">Whether the character that accepted the entry isn't typed after it.</param>
internal sealed record CommittedEdits(long? Version, IReadOnlyList<TextEdit> Edits, bool HasTypedCharacter);
