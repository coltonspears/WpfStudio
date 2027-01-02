using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The open files with the numbers and windows that extensions know them by.
/// </summary>
internal interface IRunningDocuments
{
    /// <summary>
    /// Every open file.
    /// </summary>
    IReadOnlyList<RunningDocument> All { get; }

    /// <summary>
    /// The file that the user works in, or null.
    /// </summary>
    RunningDocument? Active { get; }

    /// <summary>
    /// The file with a number, or null.
    /// </summary>
    /// <param name="cookie">The number.</param>
    RunningDocument? Find(uint cookie);

    /// <summary>
    /// The entry of a file, or null when it isn't open.
    /// </summary>
    /// <param name="path">The file.</param>
    RunningDocument? Find(string path);

    /// <summary>
    /// The entry of a document. It gets one when it has none yet.
    /// </summary>
    /// <param name="document">The document.</param>
    RunningDocument Of(IIdeDocument document);

    /// <summary>
    /// Opens a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its entry. Null for a file that isn't shown as text.</returns>
    RunningDocument? Open(string path);

    /// <summary>
    /// Adds a listener.
    /// </summary>
    /// <param name="listener">The listener.</param>
    /// <param name="cookie">The number to remove it by.</param>
    /// <returns>A result of COM.</returns>
    int Add(IVsRunningDocTableEvents? listener, out uint cookie);

    /// <summary>
    /// Removes a listener.
    /// </summary>
    /// <param name="cookie">Its number.</param>
    /// <returns>A result of COM.</returns>
    int Remove(uint cookie);
}
