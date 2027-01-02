namespace WpfStudio.Extensions.Host;

/// <summary>
/// Takes what went wrong in an extension, where the window can go on without it.
/// </summary>
internal interface ITroubles
{
    /// <summary>
    /// Tells the user.
    /// </summary>
    /// <param name="source">The extension's object that failed, or the one that called it, or the extension's name.</param>
    /// <param name="error">What went wrong.</param>
    void Tell(object? source, Exception error);
}
