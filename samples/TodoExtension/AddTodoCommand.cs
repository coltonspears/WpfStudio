using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;

namespace TodoExtension;

/// <summary>
/// Writes a comment above the line with the caret.
/// </summary>
/// <param name="documents">The open files.</param>
public sealed class AddTodoCommand(IIdeDocuments documents) : ICommandHandler
{
    private const string Beginning = "// TODO: ";

    /// <inheritdoc/>
    public void Refresh(ContributedCommand command) => command.IsEnabled = documents.Active is { IsReadOnly: false } document && IsCSharp(document);

    /// <inheritdoc/>
    public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        if (documents.Active is not { IsReadOnly: false } document || !IsCSharp(document))
        {
            return Task.CompletedTask;
        }

        var text = document.Text;
        var line = document.Caret == 0 ? 0 : text.LastIndexOf('\n', document.Caret - 1) + 1;
        var indent = string.Concat(text.Skip(line).TakeWhile(character => character is ' ' or '\t'));
        document.Edit([new DocumentEdit(line, 0, $"{indent}{Beginning}{argument}{Environment.NewLine}")]);
        document.Select(line + indent.Length + Beginning.Length + (argument?.Length ?? 0), 0);

        return Task.CompletedTask;
    }

    private static bool IsCSharp(IIdeDocument document) => document.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
}
