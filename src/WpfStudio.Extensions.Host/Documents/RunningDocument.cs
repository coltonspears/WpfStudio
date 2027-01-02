using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// An entry of the running document table.
/// </summary>
/// <param name="Cookie">The number that extensions know it by.</param>
/// <param name="Document">The document.</param>
/// <param name="Data">Its data.</param>
/// <param name="Frame">Its window.</param>
internal sealed record RunningDocument(uint Cookie, IIdeDocument Document, TextDocumentData Data, DocumentFrame Frame)
{
    /// <summary>
    /// How many extensions hold it for reading.
    /// </summary>
    public uint ReadLocks { get; set; }

    /// <summary>
    /// How many hold it for changing. The editor itself is the first.
    /// </summary>
    public uint EditLocks { get; set; } = 1;
}
