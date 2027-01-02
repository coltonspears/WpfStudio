namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item that knows its place among those beside it.
/// </summary>
public interface IPrioritizedComparable : IComparable
{
    int Priority { get; }
}
