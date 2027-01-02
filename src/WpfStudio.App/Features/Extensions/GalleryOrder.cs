namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// The order of the extensions in the gallery's list.
/// </summary>
public enum GalleryOrder
{
    /// <summary>
    /// What was published last comes first.
    /// </summary>
    Newest,

    /// <summary>
    /// By name.
    /// </summary>
    Name,

    /// <summary>
    /// By publisher, and by name within one publisher.
    /// </summary>
    Publisher
}
