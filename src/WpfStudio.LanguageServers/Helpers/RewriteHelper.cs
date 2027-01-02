using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Has servers lay out code and rename symbols.
/// </summary>
/// <param name="servers">The servers.</param>
internal sealed class RewriteHelper(IServerDirectory servers) : IRewriteHelper
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<DocumentEdit>?> FormatAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        var isPart = place.SelectionLength > 0;
        if (servers.Find(place.Path, isPart ? Ability.RangeFormatting : Ability.Formatting) is not [var known, ..])
        {
            return null;
        }

        var text = known.Text;
        var answer = await known.Server.AskAsync(isPart ? "textDocument/rangeFormatting" : "textDocument/formatting", new
        {
            TextDocument = text.Reference,
            Range = isPart ? text.RangeOf(place.SelectionStart, place.SelectionLength) : null,
            Options = new
            {
                text.Document.TabSize,
                InsertSpaces = !text.Lines.Text.Contains("\n\t")
            }
        }, cancellationToken);

        return [.. Json.ReadAll<TextEdit>(answer).Select(text.EditOf)];
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<FileEdits>?> RenameAsync(CodePlace place, string name, CancellationToken cancellationToken = default)
    {
        foreach (var known in servers.Find(place.Path, Ability.Rename))
        {
            var answer = await known.Server.AskAsync("textDocument/rename", new
            {
                TextDocument = known.Text.Reference,
                Position = known.Text.Lines.PositionAt(place.Offset),
                NewName = name
            }, cancellationToken);
            if (Json.Read<WorkspaceEdit>(answer) is { } edit && await known.Server.Edits.ReadAsync(edit, cancellationToken) is { Count: > 0 } files)
            {
                return files;
            }
        }

        return null;
    }
}
