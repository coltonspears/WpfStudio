namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Sent after a server has been told of a file or of a change in it.
/// </summary>
/// <param name="Known">The file and the server.</param>
internal sealed record TextSentMessage(KnownText Known);
