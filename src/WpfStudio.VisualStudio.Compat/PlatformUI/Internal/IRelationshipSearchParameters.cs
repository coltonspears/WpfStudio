using Microsoft.VisualStudio.Shell;

namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// What a search looks for, and when it is no longer wanted.
/// </summary>
public interface IRelationshipSearchParameters : ISolutionSearchParameters
{
    System.Threading.CancellationToken CancellationToken { get; }
}
