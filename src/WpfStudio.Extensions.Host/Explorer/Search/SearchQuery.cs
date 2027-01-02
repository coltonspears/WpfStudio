using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Explorer.Search;

/// <summary>
/// The text that is searched for. WpfStudio takes it as a whole, so it is one word.
/// </summary>
/// <param name="text">The text.</param>
internal sealed class SearchQuery(string text) : IVsSearchQuery, IVsSearchToken
{
    /// <inheritdoc/>
    public string SearchString => text;

    /// <inheritdoc/>
    public string OriginalTokenText => text;

    /// <inheritdoc/>
    public string ParsedTokenText => text;

    /// <inheritdoc/>
    public uint TokenStartPosition => 0;

    /// <inheritdoc cref="IVsSearchQuery.ParseError"/>
    public uint ParseError => 0;

    /// <inheritdoc/>
    public uint GetTokens(uint dwMaxTokens, IVsSearchToken[] rgpSearchTokens)
    {
        if (dwMaxTokens > 0 && rgpSearchTokens is [_, ..])
        {
            rgpSearchTokens[0] = this;
        }

        return 1;
    }
}
