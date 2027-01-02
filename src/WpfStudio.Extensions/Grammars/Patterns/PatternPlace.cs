namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// What is known about the place from which a pattern is looked for.
/// </summary>
/// <param name="IsFirstLine">Whether it is in the file's first line, where "\A" fits.</param>
/// <param name="IsAnchored">Whether a block has just begun there, where "\G" fits.</param>
internal readonly record struct PatternPlace(bool IsFirstLine, bool IsAnchored);
