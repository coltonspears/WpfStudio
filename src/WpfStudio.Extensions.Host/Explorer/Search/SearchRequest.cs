using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Explorer.Search;

/// <summary>
/// One search in Solution Explorer: for names, also of what isn't in the solution, but not in the contents of files.
/// </summary>
/// <param name="text">The text.</param>
/// <param name="cancellationToken">Ends it.</param>
internal sealed class SearchRequest(string text, CancellationToken cancellationToken) : IRelationshipSearchParameters, ISolutionSearchOptions
{
    /// <summary>
    /// As many as anyone would look through.
    /// </summary>
    public const int Most = 200;

    /// <inheritdoc/>
    public IVsSearchQuery SearchQuery { get; } = new SearchQuery(text);

    /// <inheritdoc/>
    public ISolutionSearchOptions Options => this;

    /// <inheritdoc/>
    public uint MaximumResults => Most;

    /// <inheritdoc/>
    public CancellationToken CancellationToken => cancellationToken;

    /// <inheritdoc/>
    public bool SearchFileContents => false;

    /// <inheritdoc/>
    public bool SearchExternalItems => true;

    /// <inheritdoc/>
    public void OnMaximumResultsExceeded()
    {
    }
}
