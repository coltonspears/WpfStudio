using Newtonsoft.Json.Linq;
using WpfStudio.LanguageServers.Connection;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// What a server says that it can do.
/// </summary>
/// <param name="all">Its list.</param>
internal sealed class ServerAbilities(JToken? all)
{
    private const int WholeText = 1;
    private const int Changes = 2;

    /// <summary>
    /// Whether the server wants to hear of changes at all.
    /// </summary>
    public bool HasTextSync => SyncKind is WholeText or Changes;

    /// <summary>
    /// Whether the changes are enough for it, instead of the whole text each time.
    /// </summary>
    public bool HasChangeSync => SyncKind == Changes;

    /// <summary>
    /// Whether it wants to hear when a file is saved.
    /// </summary>
    public bool HasSaveSync => all.Part("textDocumentSync").Part("save") is { } save && !IsFalse(save);

    /// <summary>
    /// Whether it wants the text with that.
    /// </summary>
    public bool HasSavedText => all.Part("textDocumentSync").Part("save").Part("includeText")?.Value<bool>() == true;

    private int SyncKind => all.Part("textDocumentSync") switch
    {
        JObject details => details.Part("change")?.Value<int>() ?? 0,
        { } kind        => kind.Value<int>(),
        _               => 0
    };

    /// <summary>
    /// Whether it knows something.
    /// </summary>
    /// <param name="ability">The ability's name in the protocol, such as "hoverProvider".</param>
    public bool Has(string ability) => all.Part(ability) is { } value && !IsFalse(value);

    /// <summary>
    /// Whether it answers in two steps.
    /// </summary>
    /// <param name="ability">The ability's name.</param>
    public bool Resolves(string ability) => all.Part(ability).Part("resolveProvider")?.Value<bool>() == true;

    /// <summary>
    /// The characters that bring something up.
    /// </summary>
    /// <param name="ability">The ability's name.</param>
    /// <param name="list">The list's name.</param>
    public string TriggersOf(string ability, string list = "triggerCharacters") =>
        string.Concat((all.Part(ability).Part(list) as JArray ?? []).Select(character => character.Value<string>()).Where(character => character?.Length == 1));

    private static bool IsFalse(JToken value) => value.Type == JTokenType.Boolean && !value.Value<bool>();
}
