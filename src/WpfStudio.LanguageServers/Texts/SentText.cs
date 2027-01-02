using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers.Protocol;

namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// An open file as the server knows it.
/// </summary>
/// <param name="Document">The file.</param>
/// <param name="Uri">Its address.</param>
/// <param name="Version">How often it has changed.</param>
/// <param name="Lines">Its text.</param>
internal sealed record SentText(IIdeDocument Document, string Uri, int Version, TextLines Lines)
{
    /// <summary>
    /// Names the file in a message.
    /// </summary>
    public FileReference Reference => new(Uri);

    /// <summary>
    /// Translates a change that the server wants.
    /// </summary>
    /// <param name="edit">The change.</param>
    public DocumentEdit EditOf(TextEdit edit) => Lines.EditOf(edit);

    /// <summary>
    /// A part of the text in the protocol's terms.
    /// </summary>
    /// <param name="start">Where it begins.</param>
    /// <param name="length">How long it is.</param>
    public CodeRange RangeOf(int start, int length) => new(Lines.PositionAt(start), Lines.PositionAt(start + length));
}
