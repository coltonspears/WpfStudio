using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// What could be typed.
/// </summary>
internal sealed record CompletionList
{
    /// <summary>
    /// Whether more typing may bring up other entries.
    /// </summary>
    public bool IsIncomplete { get; init; }

    /// <summary>
    /// The entries as they came, because the server wants them back that way when it is asked for more about one.
    /// </summary>
    public IReadOnlyList<JObject> Items { get; init; } = [];
}
