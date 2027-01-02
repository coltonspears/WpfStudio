namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A part of a text.
/// </summary>
/// <param name="Start">Where it begins.</param>
/// <param name="End">Where the text after it begins.</param>
internal sealed record CodeRange(CodePosition Start, CodePosition End);
