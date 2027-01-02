namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A change of a text.
/// </summary>
/// <param name="Range">What is replaced.</param>
/// <param name="NewText">What comes in its place.</param>
internal sealed record TextEdit(CodeRange Range, string NewText);
