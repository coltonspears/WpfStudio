namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// A gallery the user added.
/// </summary>
/// <param name="Name">What the user calls it.</param>
/// <param name="Address">The address of its Atom feed.</param>
public sealed record GallerySource(string Name, string Address);
