using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Signatures;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers for the parameters of a call.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class SignatureHelper(IServerDirectory servers) : ISignatureHelper
{
    /// <inheritdoc/>
    public bool Begins(CodePlace place, char typed) =>
        servers
            .Find(place.Path, Ability.Signatures)
            .Any(known => known.Server.Abilities.TriggersOf(Ability.Signatures).Contains(typed) || known.Server.Abilities.TriggersOf(Ability.Signatures, "retriggerCharacters").Contains(typed));

    /// <inheritdoc/>
    public async Task<CallSignatures?> FindAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        foreach (var known in servers.Find(place.Path, Ability.Signatures))
        {
            var answer = await known.Server.AskAsync("textDocument/signatureHelp", new PlaceQuestion(known.Text.Reference, known.Text.Lines.PositionAt(place.Offset)), cancellationToken);
            if (Json.Read<SignatureAnswer>(answer) is { Signatures: { Count: > 0 } signatures } found)
            {
                var active = Math.Clamp(found.ActiveSignature ?? 0, 0, signatures.Count - 1);

                return new CallSignatures([.. signatures.Select(SignatureOf)], active, signatures[active].ActiveParameter ?? found.ActiveParameter ?? 0);
            }
        }

        return null;
    }

    private static CallSignature SignatureOf(SignatureEntry entry) =>
        new(entry.Label, Markup.ReadPlain(entry.Documentation), [.. (entry.Parameters ?? []).Select(parameter => new CallParameter(TextOf(entry.Label, parameter.Label), Markup.ReadPlain(parameter.Documentation)))]);

    private static string TextOf(string signature, JToken? label)
    {
        if (label is not JArray { Count: 2 } range)
        {
            return label?.Value<string>() ?? "";
        }

        var start = Math.Clamp(range[0].Value<int>(), 0, signature.Length);

        return signature[start..Math.Clamp(range[1].Value<int>(), start, signature.Length)];
    }
}
