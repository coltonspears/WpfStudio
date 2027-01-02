using System.ComponentModel.Composition;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Undo;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// The texts of open files as extensions see them, one for each file however many editors show it.
/// </summary>
[Export]
internal sealed class OpenTexts
{
    private readonly Dictionary<TextDocument, OpenText> _texts = [];
    private readonly ITextBufferFactoryService _buffers;
    private readonly TextKinds _kinds;
    private readonly TextFiles _files;
    private readonly IIdeDocuments _documents;
    private readonly IRunningDocuments _running;

    /// <summary>
    /// Begins without any.
    /// </summary>
    /// <param name="buffers">Makes texts.</param>
    /// <param name="kinds">The kinds of files.</param>
    /// <param name="files">The files behind texts.</param>
    /// <param name="documents">The documents of the window.</param>
    /// <param name="running">The open files in their older form.</param>
    [ImportingConstructor]
    public OpenTexts(ITextBufferFactoryService buffers, TextKinds kinds, TextFiles files, IIdeDocuments documents, IRunningDocuments running)
    {
        _buffers = buffers;
        _kinds = kinds;
        _files = files;
        _documents = documents;
        _running = running;
    }

    /// <summary>
    /// The text of an open file.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="document">The text that WpfStudio edits.</param>
    public OpenText Get(IIdeDocument file, TextDocument document)
    {
        if (_texts.TryGetValue(document, out var text))
        {
            return text;
        }

        var buffer = _buffers.CreateTextBuffer(document.Text, _kinds.Of(file.Path));
        buffer.TakeThreadOwnership();
        buffer.Properties[typeof(DocumentUndoHistory)] = new DocumentUndoHistory(document);

        // Extensions ask the older form, which they look for under this key, for the path of the file.
        buffer.Properties[typeof(IVsTextBuffer)] = _running.Of(file).Data;
        var textFile = new TextFile(file, buffer, _documents);
        text = new OpenText(file, document, buffer, textFile);
        _texts.Add(document, text);
        _files.Add(textFile);

        return text;
    }

    /// <summary>
    /// Finds the open text of a buffer, or null.
    /// </summary>
    /// <param name="buffer">The text that extensions see.</param>
    public OpenText? Find(ITextBuffer buffer) => _texts.Values.FirstOrDefault(text => ReferenceEquals(text.Buffer, buffer));

    /// <summary>
    /// Finds the open text of a file, or null.
    /// </summary>
    /// <param name="path">The file.</param>
    public OpenText? Find(string path) => _texts.Values.FirstOrDefault(text => text.File.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The file is no longer open.
    /// </summary>
    /// <param name="text">Its text.</param>
    public void Close(OpenText text)
    {
        _texts.Remove(text.Document);
        if (text.TextFile is { } file)
        {
            _files.Remove(file);
        }

        text.Link.Dispose();
    }
}
