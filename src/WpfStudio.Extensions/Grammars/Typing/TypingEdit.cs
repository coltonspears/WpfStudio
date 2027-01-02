namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// What a keystroke changes.
/// </summary>
/// <param name="Start">Where the text changes.</param>
/// <param name="Length">How much of it goes.</param>
/// <param name="Text">What comes in its place.</param>
/// <param name="Caret">Where the caret is afterwards.</param>
public sealed record TypingEdit(int Start, int Length, string Text, int Caret);
