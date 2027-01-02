namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// What entries need to work with the objects of extensions.
/// </summary>
internal interface IEntryWorkshop
{
    /// <summary>
    /// The parts that have entries.
    /// </summary>
    ITreeProviders Providers { get; }

    /// <summary>
    /// The entry for an object of an extension.
    /// </summary>
    /// <param name="item">The object.</param>
    TranslatedEntry EntryOf(object item);

    /// <summary>
    /// Asks an extension for something, and tells the user when it fails.
    /// </summary>
    /// <typeparam name="T">What is asked for.</typeparam>
    /// <param name="source">The extension's object.</param>
    /// <param name="ask">Asks for it.</param>
    /// <param name="otherwise">What to go on with when it fails.</param>
    T Try<T>(object source, Func<T> ask, T otherwise);

    /// <summary>
    /// Does something on the UI thread soon.
    /// </summary>
    /// <param name="action">What to do.</param>
    void Later(Action action);
}
