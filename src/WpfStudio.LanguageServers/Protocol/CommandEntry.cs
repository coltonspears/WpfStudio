using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A command that the server runs.
/// </summary>
/// <param name="Command">Its name.</param>
/// <param name="Arguments">What it is told.</param>
internal sealed record CommandEntry(string Command, JArray? Arguments);
