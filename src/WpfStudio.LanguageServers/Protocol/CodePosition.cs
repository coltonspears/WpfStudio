namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A place in a text.
/// </summary>
/// <param name="Line">The line, from 0.</param>
/// <param name="Character">The character in the line, from 0.</param>
internal sealed record CodePosition(int Line, int Character);
