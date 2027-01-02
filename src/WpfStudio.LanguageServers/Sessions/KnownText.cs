using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// An open file together with a server that knows it.
/// </summary>
/// <param name="Server">The server.</param>
/// <param name="Text">The file, as the server knows it by now.</param>
internal sealed record KnownText(RunningServer Server, SentText Text);
