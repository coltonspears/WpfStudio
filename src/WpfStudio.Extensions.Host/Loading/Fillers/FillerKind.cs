namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// What a type that WpfStudio doesn't have is taken for.
/// </summary>
internal enum FillerKind
{
    /// <summary>
    /// A class. Nothing can make one, so that no code ever gets an object it takes for something else.
    /// </summary>
    Class,

    /// <summary>
    /// An interface. The extension may implement it, and nobody asks for it.
    /// </summary>
    Interface,

    /// <summary>
    /// An attribute, which stands on a type or member and does nothing.
    /// </summary>
    Attribute,

    /// <summary>
    /// An enumeration or a structure.
    /// </summary>
    Value
}
