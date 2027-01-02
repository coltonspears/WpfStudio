namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// A group of a pattern whose text is kept.
/// </summary>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name. Null when it has none.</param>
/// <param name="Start">Where what is in it begins.</param>
/// <param name="Text">What is in it.</param>
internal sealed record PatternGroup(int Number, string? Name, int Start, string Text);
