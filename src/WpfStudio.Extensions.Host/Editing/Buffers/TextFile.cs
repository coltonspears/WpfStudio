using System.IO;
using System.Text;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// The file behind a text, for extensions. Saving goes the same way as the Save command.
/// </summary>
internal sealed class TextFile : ITextDocument
{
    private readonly IIdeDocument _file;
    private readonly IIdeDocuments _documents;
    private bool _wasDirty;

    /// <summary>
    /// Describes a file.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <param name="buffer">Its text.</param>
    /// <param name="documents">Saves it.</param>
    public TextFile(IIdeDocument file, ITextBuffer buffer, IIdeDocuments documents)
    {
        _file = file;
        _documents = documents;
        _wasDirty = file.IsDirty;
        TextBuffer = buffer;
        LastContentModifiedTime = LastSavedTime;
        buffer.PostChanged += OnChanged;
    }

    /// <inheritdoc/>
    public event EventHandler<EncodingChangedEventArgs>? EncodingChanged;

    /// <inheritdoc/>
    public event EventHandler<TextDocumentFileActionEventArgs>? FileActionOccurred;

    /// <inheritdoc/>
    public event EventHandler? DirtyStateChanged;

    /// <inheritdoc/>
    public string FilePath => _file.Path;

    /// <inheritdoc/>
    public ITextBuffer TextBuffer { get; }

    /// <inheritdoc/>
    public bool IsDirty => _file.IsDirty;

    /// <inheritdoc/>
    public bool IsReloading => false;

    /// <inheritdoc/>
    public DateTime LastSavedTime => File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.UtcNow;

    /// <inheritdoc/>
    public DateTime LastContentModifiedTime { get; private set; }

    /// <inheritdoc/>
    public Encoding Encoding
    {
        get;
        set
        {
            var before = field;
            field = value;
            EncodingChanged?.Invoke(this, new EncodingChangedEventArgs(before, value));
        }
    }
    = Encoding.UTF8;

    /// <inheritdoc/>
    public void SetEncoderFallback(EncoderFallback fallback)
    {
        // WpfStudio writes files itself, in the encoding they have.
    }

    /// <inheritdoc/>
    public void Rename(string newFilePath) => throw Fixed();

    /// <inheritdoc/>
    public ReloadResult Reload() => ReloadResult.Aborted;

    /// <inheritdoc/>
    public ReloadResult Reload(EditOptions options) => ReloadResult.Aborted;

    /// <inheritdoc/>
    public void Save() => UiWait.For(() => _documents.SaveAsync(_file));

    /// <inheritdoc/>
    public void SaveAs(string filePath, bool overwrite) => throw Fixed();

    /// <inheritdoc/>
    public void SaveAs(string filePath, bool overwrite, bool createFolder) => throw Fixed();

    /// <inheritdoc/>
    public void SaveAs(string filePath, bool overwrite, IContentType newContentType) => throw Fixed();

    /// <inheritdoc/>
    public void SaveAs(string filePath, bool overwrite, bool createFolder, IContentType newContentType) => throw Fixed();

    /// <inheritdoc/>
    public void SaveCopy(string filePath, bool overwrite) => SaveCopy(filePath, overwrite, createFolder: false);

    /// <inheritdoc/>
    public void SaveCopy(string filePath, bool overwrite, bool createFolder)
    {
        if (!overwrite && File.Exists(filePath))
        {
            throw new IOException($"{filePath} exists already.");
        }

        if (createFolder && Path.GetDirectoryName(filePath) is { } folder)
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllText(filePath, TextBuffer.CurrentSnapshot.GetText(), Encoding);
    }

    /// <inheritdoc/>
    public void UpdateDirtyState(bool isDirty, DateTime lastContentModifiedTime)
    {
        // Whether the file has changes follows from its text.
    }

    /// <inheritdoc/>
    public void Dispose() => TextBuffer.PostChanged -= OnChanged;

    /// <summary>
    /// Tells extensions that the file has been written.
    /// </summary>
    public void OnSaved()
    {
        FileActionOccurred?.Invoke(this, new TextDocumentFileActionEventArgs(FilePath, LastSavedTime, FileActionTypes.ContentSavedToDisk));
        TellDirty();
    }

    private static NotSupportedException Fixed() => new("WpfStudio renames files itself.");

    private void OnChanged(object? sender, EventArgs e)
    {
        LastContentModifiedTime = DateTime.UtcNow;
        TellDirty();
    }

    private void TellDirty()
    {
        if (_wasDirty != IsDirty)
        {
            _wasDirty = IsDirty;
            DirtyStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
