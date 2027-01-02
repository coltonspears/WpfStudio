namespace WpfStudio.Bridge.Code;

/// <summary>
/// A line that is being typed.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Text">The file's whole text, with edits that aren't saved.</param>
/// <param name="Caret">Where the caret is in the text.</param>
public sealed record LineBeingTyped(string Path, string Text, int Caret);
