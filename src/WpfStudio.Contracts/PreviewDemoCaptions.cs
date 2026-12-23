namespace WpfStudio.Contracts;

/// <summary>Splits narration into lines short enough to read. The video's captions and its caption file use the same lines at the same times.</summary>
public static class PreviewDemoCaptions
{
    private const int MaximumLength = 110;

    /// <summary>The lines of <paramref name="narration"/> with the part of its time each takes, as fractions from 0 to 1.</summary>
    public static IReadOnlyList<(string Text, double From, double To)> Split(string narration)
    {
        var lines = Lines(narration);
        double total = Math.Max(1, lines.Sum(line => line.Length)), at = 0;
        var result = new List<(string, double, double)>();
        foreach (string line in lines)
        {
            double next = at + line.Length / total;
            result.Add((line, at, next));
            at = next;
        }
        return result;
    }

    private static List<string> Lines(string narration)
    {
        string text = string.Join(" ", narration.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var lines = new List<string>();
        while (text.Length > MaximumLength)
        {
            // At the end of a sentence where there is one far enough along, then at a pause, then between words.
            int end = LastOf(text, ". ", "? ", "! ");
            if (end < MaximumLength / 3) end = LastOf(text, ", ", "; ", ": ");
            if (end < MaximumLength / 3) end = text.LastIndexOf(' ', MaximumLength);
            if (end <= 0) end = MaximumLength;
            // The mark stays with the line that it ends.
            if (end < MaximumLength) end++;
            lines.Add(text.Substring(0, end).Trim());
            text = text.Substring(end).Trim();
        }
        if (text.Length > 0) lines.Add(text);
        return lines;
    }

    private static int LastOf(string text, params string[] marks) => marks.Max(mark => text.LastIndexOf(mark, MaximumLength, StringComparison.Ordinal));
}
