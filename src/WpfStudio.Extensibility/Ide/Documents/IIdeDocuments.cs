namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// The open documents. Every member is called on the UI thread.
/// </summary>
public interface IIdeDocuments
{
    /// <summary>
    /// The open documents in the order of their tabs.
    /// </summary>
    IReadOnlyList<IIdeDocument> Open { get; }

    /// <summary>
    /// The document that the user works in, or null.
    /// </summary>
    IIdeDocument? Active { get; }

    /// <summary>
    /// The open document of a file, or null.
    /// </summary>
    /// <param name="path">The file.</param>
    IIdeDocument? Find(string path);

    /// <summary>
    /// Opens a file, or brings its tab to the front.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The document. Null for a file that isn't shown as text, or that can't be opened.</returns>
    Task<IIdeDocument?> OpenAsync(string path);

    /// <summary>
    /// Shows a file in the preview tab, which the next preview takes over. A file that has a tab comes to the front as it is.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The document. Null for a file that isn't shown as text, or that can't be opened.</returns>
    Task<IIdeDocument?> PreviewAsync(string path);

    /// <summary>
    /// Writes a document to disk.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>False when it was not saved.</returns>
    Task<bool> SaveAsync(IIdeDocument document);

    /// <summary>
    /// Closes a document.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="unsaved">What to do with changes.</param>
    /// <returns>False when the user keeps it open.</returns>
    Task<bool> CloseAsync(IIdeDocument document, UnsavedText unsaved);

    /// <summary>
    /// Shows two files side by side.
    /// </summary>
    /// <param name="left">The first file.</param>
    /// <param name="right">The second file.</param>
    /// <param name="title">What is compared.</param>
    Task CompareAsync(string left, string right, string title);
}
