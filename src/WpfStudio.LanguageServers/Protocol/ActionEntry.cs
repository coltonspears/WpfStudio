using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Something that can be done about the code at a place.
/// </summary>
/// <param name="Title">What it does.</param>
/// <param name="Kind">Its kind, such as "quickfix" or "refactor.extract".</param>
/// <param name="Edit">What it changes.</param>
/// <param name="Command">What runs after the change. The older form of an action has only its name here.</param>
/// <param name="Arguments">What the command is told, in the older form.</param>
/// <param name="Disabled">Why it can't be done now.</param>
internal sealed record ActionEntry(string Title, string? Kind, WorkspaceEdit? Edit, JToken? Command, JArray? Arguments, JObject? Disabled);
