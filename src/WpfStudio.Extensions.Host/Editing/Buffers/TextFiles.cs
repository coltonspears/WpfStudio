using System.ComponentModel.Composition;
using System.Text;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Document;
using Microsoft.VisualStudio.Text.Implementation;
using Microsoft.VisualStudio.Text.Utilities;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// Finds the files behind texts. For files that aren't open in the window Microsoft's own implementation does the work.
/// </summary>
[Export(typeof(ITextDocumentFactoryService))]
[Export]
internal sealed class TextFiles : ITextDocumentFactoryService
{
    private readonly TextDocumentFactoryService _others;

    /// <summary>
    /// Prepares both.
    /// </summary>
    /// <param name="buffers">Makes texts.</param>
    /// <param name="detectors">Find out the encoding of files.</param>
    /// <param name="guard">Keeps failures of extensions with them.</param>
    /// <param name="whitespace">Looks after the ends of lines.</param>
    [ImportingConstructor]
    public TextFiles(
        ITextBufferFactoryService buffers,
        [ImportMany] IEnumerable<Lazy<IEncodingDetector, IEncodingDetectorMetadata>> detectors,
        GuardedOperations guard,
        IWhitespaceManagerFactory whitespace)
    {
        _others = new TextDocumentFactoryService
        {
            BufferFactoryService = buffers,
            UnorderedEncodingDetectors = [.. detectors],
            GuardedOperations = guard,
            WhitespaceManagerFactory = whitespace,
        };
        _others.TextDocumentCreated += (_, created) => TextDocumentCreated?.Invoke(this, created);
        _others.TextDocumentDisposed += (_, disposed) => TextDocumentDisposed?.Invoke(this, disposed);
    }

    /// <inheritdoc/>
    public event EventHandler<TextDocumentEventArgs>? TextDocumentCreated;

    /// <inheritdoc/>
    public event EventHandler<TextDocumentEventArgs>? TextDocumentDisposed;

    /// <summary>
    /// Connects a text in the window with its file.
    /// </summary>
    /// <param name="file">The file.</param>
    public void Add(TextFile file)
    {
        file.TextBuffer.Properties[typeof(ITextDocument)] = file;
        TextDocumentCreated?.Invoke(this, new TextDocumentEventArgs(file));
    }

    /// <summary>
    /// The file is no longer open in the window.
    /// </summary>
    /// <param name="file">The file.</param>
    public void Remove(TextFile file)
    {
        file.Dispose();
        TextDocumentDisposed?.Invoke(this, new TextDocumentEventArgs(file));
    }

    /// <inheritdoc/>
    public bool TryGetTextDocument(ITextBuffer textBuffer, out ITextDocument? textDocument)
    {
        if (textBuffer.Properties.TryGetProperty<object>(typeof(ITextDocument), out var known) && known is TextFile file)
        {
            textDocument = file;

            return true;
        }

        return _others.TryGetTextDocument(textBuffer, out textDocument);
    }

    /// <inheritdoc/>
    public ITextDocument CreateAndLoadTextDocument(string filePath, IContentType contentType) => _others.CreateAndLoadTextDocument(filePath, contentType);

    /// <inheritdoc/>
    public ITextDocument CreateAndLoadTextDocument(string filePath, IContentType contentType, Encoding encoding, out bool characterSubstitutionsOccurred) =>
        _others.CreateAndLoadTextDocument(filePath, contentType, encoding, out characterSubstitutionsOccurred);

    /// <inheritdoc/>
    public ITextDocument CreateAndLoadTextDocument(string filePath, IContentType contentType, bool attemptUtf8Detection, out bool characterSubstitutionsOccurred) =>
        _others.CreateAndLoadTextDocument(filePath, contentType, attemptUtf8Detection, out characterSubstitutionsOccurred);

    /// <inheritdoc/>
    public ITextDocument CreateTextDocument(ITextBuffer textBuffer, string filePath) => _others.CreateTextDocument(textBuffer, filePath);
}
