using System.Text.RegularExpressions;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Puts a tag on a word wherever it stands.
/// </summary>
/// <typeparam name="T">The kind of tag.</typeparam>
/// <param name="word">The word.</param>
/// <param name="tag">The tag.</param>
internal sealed class WordTagger<T>(string word, T tag) : ITagger<T>
    where T : ITag
{
    /// <inheritdoc/>
    public event EventHandler<SnapshotSpanEventArgs>? TagsChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    /// <inheritdoc/>
    public IEnumerable<ITagSpan<T>> GetTags(NormalizedSnapshotSpanCollection spans) =>
        from span in spans
        from Match match in Regex.Matches(span.GetText(), word)
        select new TagSpan<T>(new SnapshotSpan(span.Start + match.Index, match.Length), tag);
}
