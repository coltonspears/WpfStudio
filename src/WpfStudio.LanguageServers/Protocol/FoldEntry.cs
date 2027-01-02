namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A part of a file that can be folded.
/// </summary>
/// <param name="StartLine">The line where it begins.</param>
/// <param name="StartCharacter">Where in that line. Null for its end.</param>
/// <param name="EndLine">The line where it ends.</param>
/// <param name="EndCharacter">Where in that line. Null for its end.</param>
/// <param name="CollapsedText">What stands in its place while it is folded.</param>
internal sealed record FoldEntry(int StartLine, int? StartCharacter, int EndLine, int? EndCharacter, string? CollapsedText);
