namespace WpfStudio.Core.Text.PasteAs;

/// <summary>Generated C# made fit to go in at the caret of an existing file.</summary>
public static class PasteAsGeneratedCode
{
    /// <summary>
    /// Splits off what only belongs at the top of a file: the <c>using</c> directives, which are returned so they can be
    /// added at the top of the document, and <c>#nullable enable</c>, which the project decides. What is left is the code
    /// without leading or trailing blank lines.
    /// </summary>
    public static (string Code, IReadOnlyList<string> Usings) SplitHeader(string code)
    {
        var lines = PasteAsInsertion.SplitLines(code);
        var usings = new List<string>();
        var first = 0;
        for (; first < lines.Count; first++)
        {
            var line = lines[first].Trim();
            if (line.Length == 0 || line.StartsWith("#nullable", StringComparison.Ordinal)) continue;
            if (line.StartsWith("using ", StringComparison.Ordinal) && line.EndsWith(';') && !line.Contains('=', StringComparison.Ordinal))
            {
                usings.Add(line[6..^1].Trim());
                continue;
            }
            break;
        }
        var last = lines.Count - 1;
        while (last >= first && lines[last].Trim().Length == 0) last--;
        return (string.Join("\n", lines.Skip(first).Take(last - first + 1)), usings);
    }
}
