namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What is searched for.
/// </summary>
public interface IVsSearchQuery
{
    string SearchString { get; }

    uint ParseError { get; }

    uint GetTokens(uint dwMaxTokens, IVsSearchToken[] rgpSearchTokens);
}
