namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>What a search for occurrences did: the new set, the range to bring into view, and for "every occurrence" how many there were.</summary>
public sealed record MultiCaretFound(MultiCaretSet Set, MultiCaretRange Shown, int Found = 0, bool Capped = false);

/// <summary>
/// Selecting the next occurrence, or every occurrence, of what is selected. Started from a caret, the word at the caret is
/// selected first and later matches are whole words of the same case; started from a selection, the selected text is
/// matched as it is, case and all, anywhere.
/// </summary>
public static class MultiCaretSearch
{
    /// <summary>
    /// The next press of "add next occurrence". Carets that select nothing first select the word they are on; once every
    /// range selects something, the occurrence after the range added last is added, going round to the top of the text.
    /// Null when there is nothing to select or no other occurrence, or the set is full.
    /// </summary>
    public static MultiCaretFound? SelectNext(IMultiCaretText text, MultiCaretSet set)
    {
        if (set.Ranges.Any(range => range.IsEmpty))
        {
            bool all = set.Ranges.All(range => range.IsEmpty);
            var words = set.Ranges.Select(range => range.IsEmpty && WordAt(text, range.Caret) is { } word ? new MultiCaretRange(word.Start, word.End, range.Order) : range).ToArray();
            if (words.SequenceEqual(set.Ranges)) return null;
            var selected = set.With(words, set.MatchesWholeWords || all);
            return new(selected, selected.LastAdded);
        }
        if (set.IsFull) return null;
        var last = set.LastAdded;
        string term = text.Substring(last.Start, last.Length);
        foreach (int match in Matches(text, term, last.End, text.Length, set.MatchesWholeWords).Concat(Matches(text, term, 0, last.End, set.MatchesWholeWords)))
        {
            if (set.Overlaps(match, match + term.Length)) continue;
            var added = new MultiCaretRange(match, match + term.Length, set.NextOrder);
            return new(set.Add(added), added);
        }
        return null;
    }

    /// <summary>
    /// Every occurrence of the text the range added last selects, or of the word at the primary caret when nothing is
    /// selected, up to <see cref="MultiCaretSet.MaximumCarets"/>. The occurrence the primary caret was in stays the primary.
    /// </summary>
    public static MultiCaretFound? SelectAll(IMultiCaretText text, MultiCaretSet set)
    {
        string term;
        bool wholeWords;
        var source = set.Ranges.Where(range => !range.IsEmpty).OrderByDescending(range => range.Order).FirstOrDefault();
        if (source.Length > 0)
        {
            term = text.Substring(source.Start, source.Length);
            wholeWords = set.MatchesWholeWords;
        }
        else if (WordAt(text, set.Primary.Caret) is { } word)
        {
            term = text.Substring(word.Start, word.End - word.Start);
            wholeWords = true;
        }
        else return null;
        var found = new List<MultiCaretRange>();
        bool capped = false;
        int primaryOrder = -1, primary = set.Primary.Start;
        foreach (int match in Matches(text, term, 0, text.Length, wholeWords))
        {
            if (found.Count == MultiCaretSet.MaximumCarets)
            {
                capped = true;
                break;
            }
            var range = new MultiCaretRange(match, match + term.Length, found.Count + 1);
            if (primaryOrder < 0 && match <= primary && primary <= range.End) primaryOrder = range.Order;
            found.Add(range);
        }
        if (found.Count == 0) return null;
        var all = MultiCaretSet.Create(found, primaryOrder < 0 ? found[0].Order : primaryOrder, wholeWords);
        return new(all, all.Primary, found.Count, capped);
    }

    /// <summary>The identifier or number around an offset, or null when the offset touches none.</summary>
    public static (int Start, int End)? WordAt(IMultiCaretText text, int offset)
    {
        var line = text.LineAt(offset);
        int start = Math.Clamp(offset, line.Start, line.End), end = start;
        while (start > line.Start && IsWordPart(text[start - 1])) start--;
        while (end < line.End && IsWordPart(text[end])) end++;
        return end > start ? (start, end) : null;
    }

    private static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    // Matches that start in [from, to), left to right. A match may not overlap the one before it.
    private static IEnumerable<int> Matches(IMultiCaretText text, string term, int from, int to, bool wholeWords)
    {
        if (term.Length == 0) yield break;
        int at = from;
        while (at < to && at + term.Length <= text.Length)
        {
            int match = text.IndexOf(term, at, Math.Min(text.Length, to + term.Length - 1) - at);
            if (match < 0 || match >= to) yield break;
            if (!wholeWords || IsWholeWord(text, match, term.Length))
            {
                yield return match;
                at = match + term.Length;
            }
            else at = match + 1;
        }
    }

    private static bool IsWholeWord(IMultiCaretText text, int start, int length) =>
        (start == 0 || !IsWordPart(text[start - 1])) && (start + length == text.Length || !IsWordPart(text[start + length]));
}
