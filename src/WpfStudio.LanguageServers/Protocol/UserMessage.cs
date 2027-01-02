using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Something a server says to the user.
/// </summary>
/// <param name="Type">1 for an error, 2 for a warning, 3 for information and 4 for the log.</param>
/// <param name="Message">The text.</param>
/// <param name="Actions">What the user can answer, as it came, because the server wants the chosen one back that way.</param>
internal sealed record UserMessage(int Type, string Message, IReadOnlyList<JObject>? Actions);
