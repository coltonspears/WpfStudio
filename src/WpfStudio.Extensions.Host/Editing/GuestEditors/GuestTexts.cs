using System.ComponentModel.Composition;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Undo;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// The texts that editors of extensions show. Each lives as long as its buffer, which holds it.
/// </summary>
/// <param name="files">The texts of open files, which such an editor can show as well.</param>
/// <param name="documents">The documents of the window.</param>
/// <param name="running">The open files in their older form.</param>
[Export]
[method: ImportingConstructor]
internal sealed class GuestTexts(OpenTexts files, IIdeDocuments documents, IRunningDocuments running)
{
    /// <summary>
    /// The text of a buffer for an editor.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    public OpenText Of(ITextBuffer buffer) => files.Find(buffer) ?? buffer.Properties.GetOrCreateSingletonProperty(typeof(OpenText), () => Open(buffer));

    /// <summary>
    /// A buffer in its older form.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <returns>Null if it is neither that of an open file nor has <see cref="MakeDataOf"/> made one for it.</returns>
    public TextDocumentData? FindDataOf(ITextBuffer buffer)
    {
        if (files.Find(buffer) is { } file)
        {
            return running.Of(file.File).Data;
        }

        return buffer.Properties.TryGetProperty(typeof(IVsTextBuffer), out GuestTextData data) ? data : null;
    }

    /// <summary>
    /// Makes the older form of a buffer, unless it has one.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    public TextDocumentData MakeDataOf(ITextBuffer buffer) =>
        FindDataOf(buffer) ?? buffer.Properties.GetOrCreateSingletonProperty(typeof(IVsTextBuffer), () => new GuestTextData(TextOf(buffer), documents));

    /// <summary>
    /// The buffer of a text in its older form.
    /// </summary>
    /// <param name="data">The text.</param>
    /// <returns>Null if WpfStudio hasn't made it.</returns>
    public ITextBuffer? BufferOf(IVsTextBuffer? data) => data switch
    {
        GuestTextData guest   => guest.Buffer,
        TextDocumentData file => files.Find(file.Document.Path)?.Buffer,
        _                     => null
    };

    private static GuestText TextOf(ITextBuffer buffer) => buffer.Properties.GetOrCreateSingletonProperty(() => new GuestText(buffer));

    private static OpenText Open(ITextBuffer buffer)
    {
        var document = new TextDocument(buffer.CurrentSnapshot.GetText());
        buffer.Properties.GetOrCreateSingletonProperty(() => new DocumentUndoHistory(document));

        return new OpenText(TextOf(buffer), document, buffer, textFile: null);
    }
}
