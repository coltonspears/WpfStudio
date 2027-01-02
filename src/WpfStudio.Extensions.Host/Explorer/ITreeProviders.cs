using Microsoft.Internal.VisualStudio.PlatformUI;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// The parts of extensions that fill Solution Explorer.
/// </summary>
internal interface ITreeProviders
{
    /// <summary>
    /// Those that take part now, in their order. None until their libraries are loaded, which a message tells.
    /// </summary>
    IReadOnlyList<TreeProvider> Active { get; }

    /// <summary>
    /// Those that take part in the search.
    /// </summary>
    IReadOnlyList<ISearchProvider> Searches { get; }
}
