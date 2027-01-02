using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers how code could be corrected or changed.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class ActionHelper(IServerDirectory servers) : IActionHelper
{
    private const string Fix = "quickfix";

    /// <inheritdoc/>
    public async Task<CodeActionKind?> ProbeAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        var actions = await FindAsync(place, cancellationToken);

        return actions.Count == 0 ? null : actions.Min(action => action.Kind);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CodeAction>> FindAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        List<CodeAction> actions = [];
        foreach (var known in servers.Find(place.Path, Ability.Actions))
        {
            var range = known.Text.RangeOf(place.SelectionStart, place.SelectionLength);
            var asked = known.Server.Texts.Remember();
            var answer = await known.Server.AskAsync("textDocument/codeAction", new
            {
                TextDocument = known.Text.Reference,
                Range = range,
                Context = new
                {
                    Diagnostics = known.Server.Problems.At(place.Path, range)
                }
            }, cancellationToken);
            actions.AddRange((answer as JArray ?? []).Select(raw => ActionOf(known.Server, asked, raw)).OfType<CodeAction>());
        }

        return actions;
    }

    private static CodeAction? ActionOf(RunningServer server, IReadOnlyList<SentText> asked, JToken raw) => Json.Read<ActionEntry>(raw) is { Disabled: null } entry
        ? new CodeAction(entry.Title, entry.Kind?.StartsWith(Fix, StringComparison.Ordinal) == true ? CodeActionKind.Fix : CodeActionKind.Refactoring, _ => RunAsync(server, asked, raw, entry))
        : null;

    private static async Task RunAsync(RunningServer server, IReadOnlyList<SentText> asked, JToken raw, ActionEntry entry)
    {
        var full = entry;
        if (entry.Edit is null && entry.Command is null && server.Abilities.Resolves(Ability.Actions))
        {
            full = Json.Read<ActionEntry>(await server.AskAsync("codeAction/resolve", raw)) ?? entry;
        }

        if (full.Edit is { } edit && !await server.Edits.ApplyAsync(edit, asked))
        {
            server.Messages.Log($"{entry.Title}: the change could not be made.");

            return;
        }

        if (CommandOf(full) is { } command)
        {
            await server.RunAsync(command);
        }
    }

    private static CommandEntry? CommandOf(ActionEntry entry) =>
        entry.Command?.Type == JTokenType.String ? new CommandEntry(entry.Command.Value<string>() ?? "", entry.Arguments) : Json.Read<CommandEntry>(entry.Command);
}
