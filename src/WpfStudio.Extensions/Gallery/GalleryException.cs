namespace WpfStudio.Extensions.Gallery;

/// <summary>
/// A gallery that can't be reached or answers with something else than expected. The message is written for the user.
/// </summary>
public sealed class GalleryException : Exception
{
    /// <summary>
    /// Creates the exception with a message for the user.
    /// </summary>
    public GalleryException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with a message for the user and the failure behind it.
    /// </summary>
    public GalleryException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
