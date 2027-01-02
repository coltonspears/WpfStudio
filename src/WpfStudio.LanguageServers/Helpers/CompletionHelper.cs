using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers what could be typed.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class CompletionHelper(IServerDirectory servers) : ICompletionHelper
{
    private const int Invoked = 1;
    private const int ByCharacter = 2;

    /// <inheritdoc/>
    public bool Begins(CodePlace place, char typed) =>
        servers
            .Find(place.Path, Ability.Completion)
            .Any(known => IsTrigger(known.Server, typed) || Words.IsStart(typed) && Words.StartOf(known.Text.Lines.Text, place.Offset) == place.Offset - 1);

    /// <inheritdoc/>
    public async Task<CompletionOffer?> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default)
    {
        foreach (var known in servers.Find(place.Path, Ability.Completion))
        {
            var answer = await known.Server.AskAsync("textDocument/completion", new
            {
                TextDocument = known.Text.Reference,
                Position = known.Text.Lines.PositionAt(place.Offset),
                Context = ContextOf(known.Server, typed)
            }, cancellationToken);
            if (ListOf(answer) is { Items.Count: > 0 } list)
            {
                return OfferOf(known, place.Offset, list);
            }
        }

        return null;
    }

    private static object ContextOf(RunningServer server, char? typed)
    {
        var isTrigger = typed is { } character && IsTrigger(server, character);

        return new
        {
            TriggerKind = isTrigger ? ByCharacter : Invoked,
            TriggerCharacter = isTrigger ? typed.ToString() : null
        };
    }

    private static bool IsTrigger(RunningServer server, char typed) => server.Abilities.TriggersOf(Ability.Completion).Contains(typed);

    private static CompletionList? ListOf(JToken? answer) => answer is JArray entries
        ? new CompletionList
        {
            Items = [.. entries.OfType<JObject>()]
        }
        : Json.Read<CompletionList>(answer);

    private static CompletionOffer OfferOf(KnownText known, int offset, CompletionList list)
    {
        var start = Words.StartOf(known.Text.Lines.Text, offset);
        var asked = new AskedPlace(known, start, offset - start);
        var items = list.Items
            .Select(item => new CompletionItem(asked, item, Json.Read<CompletionEntry>(item) ?? new CompletionEntry()))
            .OrderBy(item => item.Order, StringComparer.OrdinalIgnoreCase);

        return new CompletionOffer(start, offset - start, [.. items])
        {
            IsCut = list.IsIncomplete
        };
    }
}
