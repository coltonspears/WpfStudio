using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers what to say about the code under the pointer.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class HoverHelper(IServerDirectory servers) : IHoverHelper
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        List<object> texts = [];
        foreach (var known in servers.Find(place.Path, Ability.Hover))
        {
            var answer = await known.Server.AskAsync("textDocument/hover", new PlaceQuestion(known.Text.Reference, known.Text.Lines.PositionAt(place.Offset)), cancellationToken);
            texts.AddRange(Markup.ReadAll(answer.Part("contents")));
        }

        return texts;
    }
}
