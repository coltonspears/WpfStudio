namespace WpfStudio.Core.Text.Compare;

/// <summary>How two sides differ, when the diff view alone would not say it.</summary>
public enum CompareVerdictKind { Different, Identical, EncodingOnly, LineEndingsOnly, FinalLineBreakOnly }

/// <summary>
/// What a comparison found, in a sentence for the reader. The diff splits lines at any break and does not count a last one, so
/// two files that differ only in line endings, or in whether the last line ends with a break, show no changed line. Said
/// plainly here, that is not mistaken for "identical", and it is not shown as every line changed either.
/// </summary>
public sealed record CompareVerdict(CompareVerdictKind Kind, string Note)
{
    public static CompareVerdict Judge(CompareContent left, CompareContent right, bool ignoreLineEndings = true)
    {
        if (string.Equals(left.Text, right.Text, StringComparison.Ordinal))
        {
            if (left.EncodingLabel.Length > 0 && right.EncodingLabel.Length > 0 && left.EncodingLabel != right.EncodingLabel)
                return new(CompareVerdictKind.EncodingOnly, $"The text is the same; only the encoding differs: {left.EncodingLabel} on the left, {right.EncodingLabel} on the right.");
            return new(CompareVerdictKind.Identical, "The two sides are identical.");
        }
        string before = Normalize(left.Text), after = Normalize(right.Text);
        if (string.Equals(before, after, StringComparison.Ordinal))
        {
            var endings = $"{Describe(left.LineEndings)} on the left, {Describe(right.LineEndings)} on the right";
            return new(CompareVerdictKind.LineEndingsOnly, ignoreLineEndings
                ? $"Only line endings differ ({endings}). Turn off Ignore line endings to see them on each line."
                : $"Only line endings differ ({endings}).");
        }
        if (string.Equals(before + "\n", after, StringComparison.Ordinal))
            return new(CompareVerdictKind.FinalLineBreakOnly, "Only the end differs: the right side ends with a line break and the left side does not.");
        if (string.Equals(before, after + "\n", StringComparison.Ordinal))
            return new(CompareVerdictKind.FinalLineBreakOnly, "Only the end differs: the left side ends with a line break and the right side does not.");
        return new(CompareVerdictKind.Different, "");
    }

    /// <summary>Every line break as \n, the way the diff reads lines.</summary>
    internal static string Normalize(string text) =>
        text.Contains('\r') ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') : text;

    private static string Describe(CompareLineEndings endings) => endings == CompareLineEndings.None ? "no line breaks" : CompareInput.LineEndingsLabel(endings);
}

/// <summary>The words a comparison is shown with: each side's label and the title.</summary>
public static class CompareLabels
{
    /// <summary>"C:\src\App.xaml · UTF-8 BOM · CRLF": what the side is, then how it is stored, so a difference there is visible.</summary>
    public static string Side(string name, CompareContent? content)
    {
        if (content is null) return name;
        var parts = new List<string>(3) { name };
        if (content.EncodingLabel.Length > 0) parts.Add(content.EncodingLabel);
        if (CompareInput.LineEndingsLabel(content.LineEndings) is { Length: > 0 } endings) parts.Add(endings);
        return string.Join("  ·  ", parts);
    }

    /// <summary>"left ↔ right", by short names.</summary>
    public static string Title(string left, string right) => $"{left} ↔ {right}";
}
