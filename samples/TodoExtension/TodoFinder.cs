using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace TodoExtension;

/// <summary>
/// Finds the comments that begin with one of the words from the settings.
/// </summary>
/// <param name="settings">The settings.</param>
public sealed class TodoFinder(IOptions<TodoSettings> settings) : ITodoFinder
{
    /// <inheritdoc/>
    public IReadOnlyList<Todo> Find(string path, string text)
    {
        var words = settings.Value.Words
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Regex.Escape)
            .ToList();
        if (words.Count == 0)
        {
            return [];
        }

        return
        [
            .. Regex
                .Matches(text, $@"(?://|<!--)\s*(?:{string.Join('|', words)})\b:?\s*(?<text>[^\r\n]*?)\s*(?:-->|\r|\n|$)")
                .Select(match => new Todo(path, match.Index, text.AsSpan(0, match.Index).Count('\n') + 1, match.Groups["text"].Value))
        ];
    }
}
