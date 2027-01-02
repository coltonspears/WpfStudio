using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// What a search looks for, and where.
/// </summary>
public interface ISolutionSearchParameters
{
    IVsSearchQuery SearchQuery { get; }

    ISolutionSearchOptions Options { get; }

    uint MaximumResults { get; }

    void OnMaximumResultsExceeded();
}
