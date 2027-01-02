using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers where symbols are declared and used.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class NavigationHelper(IServerDirectory servers) : INavigationHelper
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindDefinitionsAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        FindAsync(place, Ability.Definition, "textDocument/definition", cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindUsesAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        FindAsync(place, Ability.References, "textDocument/references", cancellationToken);

    private async Task<IReadOnlyList<CodeLocation>> FindAsync(CodePlace place, string ability, string method, CancellationToken cancellationToken = default)
    {
        List<CodeLocation> places = [];
        foreach (var known in servers.Find(place.Path, ability))
        {
            // The context is only part of the question for uses, and the other one leaves it aside.
            var answer = await known.Server.AskAsync(method, new
            {
                TextDocument = known.Text.Reference,
                Position = known.Text.Lines.PositionAt(place.Offset),
                Context = new
                {
                    IncludeDeclaration = true
                }
            }, cancellationToken);
            places.AddRange(Json.ReadAll<FoundPlace>(answer).Select(LocationOf).OfType<CodeLocation>());
        }

        return places;
    }

    private static CodeLocation? LocationOf(FoundPlace place) =>
        FileUri.PathOf(place.TargetUri ?? place.Uri) is { } path && (place.TargetSelectionRange ?? place.Range) is { } range
            ? new CodeLocation(path, range.Start.Line + 1, range.Start.Character + 1)
            : null;
}
