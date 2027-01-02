namespace Microsoft.Internal.VisualStudio.PlatformUI;

/// <summary>
/// An item of a tree that says what can be done with it: it gives an object for each thing it supports.
/// </summary>
public interface IInteractionPatternProvider
{
    TPattern GetPattern<TPattern>()
        where TPattern : class;
}
