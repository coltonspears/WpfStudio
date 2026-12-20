// The implementations as they were before the typing-path changes, kept unchanged as the oracles the new ones are compared with.
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests.Typing.Oracles;

internal static class OriginalTextHelpers
{
    /// <summary><see cref="TextChange.Between"/>, with its end compared one character at a time.</summary>
    public static TextChange Between(string before, string after)
    {
        int prefix = before.AsSpan().CommonPrefixLength(after.AsSpan());
        int suffix = 0, limit = Math.Min(before.Length, after.Length) - prefix;
        while (suffix < limit && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        return new(prefix, before.Length - suffix - prefix, after.Length - suffix - prefix);
    }

    /// <summary>The common end <see cref="LineAnchors.Follow"/> compared one character at a time.</summary>
    public static int CommonSuffixLength(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int length = 0, max = Math.Min(first.Length, second.Length);
        while (length < max && first[first.Length - 1 - length] == second[second.Length - 1 - length]) length++;
        return length;
    }

    /// <summary><see cref="LineAnchors.LineText"/>, which listed every line start up to the line.</summary>
    public static string LineText(string text, int line)
    {
        var starts = LineAnchors.LineStarts(text, line);
        if (line < 1 || line > starts.Count) return "";
        int start = starts[line - 1], end = text.IndexOf('\n', start);
        return text.AsSpan(start, (end < 0 ? text.Length : end) - start).Trim().ToString();
    }
}

/// <summary>The inline hints of the editor's hint generator, which made a new list and a new hint for each one on every edit.</summary>
internal sealed class OriginalInlayHints
{
    public List<InlayHint> Hints { get; private set; } = [];
    public void Set(IReadOnlyList<InlayHint> hints) => Hints = [.. hints.OrderBy(hint => hint.Position).DistinctBy(hint => hint.Position)];

    public void Shift(int offset, int removed, int inserted)
    {
        if (Hints.Count == 0) return;
        var shifted = new List<InlayHint>(Hints.Count);
        foreach (var hint in Hints)
            if (DecorationOffsets.MapPoint(hint.Position, offset, removed, inserted) is { } position) shifted.Add(hint with { Position = position });
        Hints = shifted;
    }
}
