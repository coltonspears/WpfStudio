namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// The helpers with code that extensions made for WpfStudio have added. They come and go while the window is open.
/// </summary>
public interface ICodeHelperTable
{
    /// <summary>
    /// Adds somebody who knows something about code.
    /// </summary>
    /// <param name="helper">Implements one or more of the helpers' interfaces.</param>
    /// <returns>Takes it out again when disposed.</returns>
    IDisposable Add(object helper);

    /// <summary>
    /// Some helpers, and after them those of one kind that were added. Each time the result is gone through it has those that are there then.
    /// </summary>
    /// <typeparam name="T">The kind of helper.</typeparam>
    /// <param name="others">The helpers to begin with.</param>
    IEnumerable<T> After<T>(IEnumerable<T> others);
}
