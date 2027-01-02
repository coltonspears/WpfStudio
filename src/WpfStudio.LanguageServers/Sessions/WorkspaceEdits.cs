using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// Makes the changes that a server wants in one or more files.
/// </summary>
/// <param name="documents">The open files.</param>
internal sealed class WorkspaceEdits(IIdeDocuments documents)
{
    /// <summary>
    /// Translates changes, which needs the texts of all files.
    /// </summary>
    /// <param name="edit">The changes.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The changes. Null when files would have to be made, renamed or deleted, which WpfStudio tells servers not to ask for.</returns>
    public async Task<IReadOnlyList<FileEdits>?> ReadAsync(WorkspaceEdit edit, CancellationToken cancellationToken = default)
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

        if (files.Count == 0)
        {
            files.AddRange((edit.Changes ?? []).Select(file => new FileChanges(new FileReference(file.Key), file.Value)));
        }

        List<FileEdits> found = [];
        foreach (var file in files.Where(file => file.Edits is { Count: > 0 }))
        {
            if (FileUri.PathOf(file.TextDocument?.Uri) is not { } path)
            {
                return null;
            }

            var lines = new TextLines(documents.Find(path)?.Text ?? await File.ReadAllTextAsync(path, cancellationToken));
            found.Add(new FileEdits(path, [.. (file.Edits ?? []).Select(lines.EditOf)]));
        }

        return found;
    }

    /// <summary>
    /// Makes changes. Files that aren't open are opened for it, so that the user sees them and can undo them.
    /// </summary>
    /// <param name="edit">The changes.</param>
    /// <returns>Whether all of them were made.</returns>
    public async Task<bool> ApplyAsync(WorkspaceEdit edit)
    {
        if (await ReadAsync(edit) is not { } files)
        {
            return false;
        }

        foreach (var file in files)
        {
            if ((documents.Find(file.Path) ?? await documents.OpenAsync(file.Path)) is not { IsReadOnly: false } document)
            {
                return false;
            }

            document.Edit(file.Edits);
        }

        return true;
    }
}
