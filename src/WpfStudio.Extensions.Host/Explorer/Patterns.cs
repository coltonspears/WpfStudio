using Microsoft.Internal.VisualStudio.PlatformUI;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Asks the objects of extensions what can be done with them.
/// </summary>
internal static class Patterns
{
    /// <summary>
    /// What an object offers for one purpose. Null when it has nothing for it.
    /// </summary>
    /// <typeparam name="T">The purpose.</typeparam>
    /// <param name="item">The object.</param>
    public static T? PatternOf<T>(this object item)
        where T : class => item is IInteractionPatternProvider provider ? provider.GetPattern<T>() : item as T;

    /// <summary>
    /// How an object looks. Not every object that can be drawn says so when it is asked for its patterns.
    /// </summary>
    /// <param name="item">The object.</param>
    public static ITreeDisplayItem? LooksOf(this object item) => item.PatternOf<ITreeDisplayItem>() ?? item as ITreeDisplayItem;
}
