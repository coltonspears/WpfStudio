using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;

namespace TodoExtension;

/// <summary>
/// Says under the pointer how many comments the file has.
/// </summary>
/// <param name="documents">The open files.</param>
/// <param name="finder">Finds the comments.</param>
public sealed class TodoHover(IIdeDocuments documents, ITodoFinder finder) : IHoverHelper
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        if (documents.Find(place.Path) is not { } document)
        {
            return Task.FromResult<IReadOnlyList<object>>([]);
        }

        var text = document.Text;
        var todos = finder.Find(place.Path, text);
        var number = todos.ToList().FindIndex(todo => place.Offset >= todo.Start && !text.AsSpan(todo.Start, place.Offset - todo.Start).Contains('\n'));

        return Task.FromResult<IReadOnlyList<object>>(number < 0 ? [] : [new MarkdownText($"To-do comment **{number + 1}** of {todos.Count} in this file")]);
    }
}
