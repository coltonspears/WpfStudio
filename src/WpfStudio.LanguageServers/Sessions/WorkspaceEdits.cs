using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Makes the changes that a server wants in one or more files. Changes for a text that is no longer the present one are refused,
/// because their places would be wrong in it.
/// </summary>
/// <param name="documents">The open files.</param>
/// <param name="texts">The files as the server knows them.</param>
internal sealed class WorkspaceEdits(IIdeDocuments documents, SentTexts texts)
{
    /// <summary>
    /// Translates changes, which needs the texts of all files.
    /// </summary>
    /// <param name="edit">The changes.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>
    /// The changes. Null when they are for an earlier text, or when files would have to be made, renamed or deleted, which WpfStudio
    /// tells servers not to ask for.
    /// </returns>
    public async Task<IReadOnlyList<FileEdits>?> ReadAsync(WorkspaceEdit edit, CancellationToken cancellationToken = default)
    {
        if (TargetsOf(edit, asked: null) is not { } targets)
        {
            return null;
        }

        // All of them before the first is translated, because text can be typed while a file is read.
        var closed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets.Where(target => documents.Find(target.Path) is null))
        {
            closed[target.Path] = await File.ReadAllTextAsync(target.Path, cancellationToken);
        }

        List<FileEdits> found = [];
        foreach (var target in targets)
        {
            if ((documents.Find(target.Path)?.Text ?? closed.GetValueOrDefault(target.Path)) is not { } text || !target.Fits(text))
            {
                return null;
            }

            found.Add(new FileEdits(target.Path, target.Translate(text)));
        }

        return found;
    }

    /// <summary>
    /// Makes changes, all or none. Files that aren't open are opened for it, so that the user sees them and can undo them.
    /// </summary>
    /// <param name="edit">The changes.</param>
    /// <param name="asked">What the server knew when it was asked for them. Null when it wants them by itself.</param>
    /// <returns>Whether they were made.</returns>
    public async Task<bool> ApplyAsync(WorkspaceEdit edit, IReadOnlyList<SentText>? asked = null)
    {
        if (TargetsOf(edit, asked) is not { } targets || targets.Any(target => documents.Find(target.Path) is { } open && !target.Fits(open.Text)))
        {
            return false;
        }

        List<IIdeDocument> opened = [];
        foreach (var target in targets)
        {
            if ((documents.Find(target.Path) ?? await documents.OpenAsync(target.Path)) is not { IsReadOnly: false } document)
            {
                return false;
            }

            opened.Add(document);
        }

        // Once more, because text can be typed while a file is opened. From here on nothing waits.
        var pairs = targets.Zip(opened).ToList();
        if (pairs.Any(pair => !pair.First.Fits(pair.Second.Text)))
        {
            return false;
        }

        var changes = pairs.Select(pair => pair.First.Translate(pair.Second.Text)).ToList();
        foreach (var (document, edits) in opened.Zip(changes))
        {
            document.Edit(edits);
        }

        return true;
    }

    private List<Target>? TargetsOf(WorkspaceEdit edit, IReadOnlyList<SentText>? asked)
    {
        if (FilesOf(edit) is not { } files)
        {
            return null;
        }

        List<Target> targets = [];
        foreach (var file in files)
        {
            if (file.Edits is not { Count: > 0 } edits)
            {
                continue;
            }

            if (FileUri.PathOf(file.TextDocument?.Uri) is not { } path)
            {
                return null;
            }

            var version = file.TextDocument?.Version ?? 0;
            var now = texts.Find(path);
            if (version > 0 && now is not null && now.Version != version)
            {
                return null;
            }

            // A version names the text. Without one, the text that the server had when it was asked is meant.
            var then = asked?.FirstOrDefault(text => text.Document.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            var meant = version > 0 ? now ?? then : then ?? now;
            targets.Add(new Target(path, edits, meant?.Lines.Text ?? documents.Find(path)?.Text));
        }

        return targets;
    }

    private static List<FileChanges>? FilesOf(WorkspaceEdit edit)
    {
        List<FileChanges> files = [];
        foreach (var change in edit.DocumentChanges ?? [])
        {
            if (change.Part("kind") is not null || Json.Read<FileChanges>(change) is not { } file)
            {
                return null;
            }

            files.Add(file);
        }

        return files.Count > 0 ? files : [.. (edit.Changes ?? []).Select(file => new FileChanges(new VersionedFile(file.Key), file.Value))];
    }

    /// <summary>
    /// A file to change.
    /// </summary>
    /// <param name="Path">The file.</param>
    /// <param name="Edits">The changes.</param>
    /// <param name="Meant">The text they are for. Null for a closed file, of which the server was told nothing.</param>
    private sealed record Target(string Path, IReadOnlyList<TextEdit> Edits, string? Meant)
    {
        /// <summary>
        /// Whether the changes are for a text.
        /// </summary>
        /// <param name="text">The text.</param>
        public bool Fits(string text) => Meant is null || Meant == text;

        /// <summary>
        /// The changes with places in the whole text.
        /// </summary>
        /// <param name="text">The text.</param>
        public IReadOnlyList<DocumentEdit> Translate(string text)
        {
            var lines = new TextLines(text);

            return [.. Edits.Select(lines.EditOf)];
        }
    }
}
