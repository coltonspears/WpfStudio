using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Keeps a server up to date with the texts of the open files.
/// </summary>
/// <param name="connection">The server.</param>
/// <param name="abilities">What it wants to know.</param>
internal sealed class SentTexts(ServerConnection connection, ServerAbilities abilities)
{
    private readonly Dictionary<IIdeDocument, SentText> _texts = [];

    /// <summary>
    /// The files that the server knows.
    /// </summary>
    public IReadOnlyCollection<SentText> All => _texts.Values;

    /// <summary>
    /// Keeps what the server knows at this moment, to go with a question until its answer has come.
    /// </summary>
    public IReadOnlyList<SentText> Remember() => [.. _texts.Values];

    /// <summary>
    /// Finds a file.
    /// </summary>
    /// <param name="path">Its path.</param>
    public SentText? Find(string path) => _texts.Values.FirstOrDefault(text => text.Document.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Tells the server of a file.
    /// </summary>
    /// <param name="document">The file.</param>
    /// <param name="language">Its language.</param>
    /// <returns>The file as the server knows it.</returns>
    public SentText Open(IIdeDocument document, string language)
    {
        if (_texts.TryGetValue(document, out var known))
        {
            return known;
        }

        var text = new SentText(document, FileUri.Of(document.Path), 1, new TextLines(document.Text));
        _texts.Add(document, text);
        connection.Tell("textDocument/didOpen", new
        {
            TextDocument = new
            {
                text.Uri,
                LanguageId = language,
                text.Version,
                text.Lines.Text
            }
        });

        return text;
    }

    /// <summary>
    /// Tells the server what has changed in a file since the last time.
    /// </summary>
    /// <param name="sent">The file as the server knows it.</param>
    /// <returns>The file as it is.</returns>
    public SentText Sync(SentText sent)
    {
        var text = sent.Document.Text;
        if (ReferenceEquals(text, sent.Lines.Text) || text == sent.Lines.Text)
        {
            return sent;
        }

        var now = sent with
        {
            Version = sent.Version + 1,
            Lines = new TextLines(text)
        };
        _texts[sent.Document] = now;
        if (abilities.HasTextSync)
        {
            connection.Tell("textDocument/didChange", new
            {
                TextDocument = new
                {
                    now.Uri,
                    now.Version
                },
                ContentChanges = new[] { ChangeOf(sent, text) }
            });
        }

        return now;
    }

    /// <summary>
    /// Tells the server that a file was saved.
    /// </summary>
    /// <param name="sent">The file.</param>
    public void Save(SentText sent)
    {
        var now = Sync(sent);
        if (abilities.HasSaveSync)
        {
            connection.Tell("textDocument/didSave", new
            {
                TextDocument = now.Reference,
                Text = abilities.HasSavedText ? now.Lines.Text : null
            });
        }
    }

    /// <summary>
    /// Tells the server that a file was closed.
    /// </summary>
    /// <param name="sent">The file.</param>
    public void Close(SentText sent)
    {
        _texts.Remove(sent.Document);
        connection.Tell("textDocument/didClose", new
        {
            TextDocument = sent.Reference
        });
    }

    private object ChangeOf(SentText sent, string text)
    {
        if (!abilities.HasChangeSync)
        {
            return new { Text = text };
        }

        var change = TextChange.Between(sent.Lines.Text, text);

        return new
        {
            Range = sent.RangeOf(change.Start, change.Length),
            change.Text
        };
    }
}
