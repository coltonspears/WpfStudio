namespace WpfStudio.Core.Text;

/// <summary>Folding for .sln files: each project, section and the Global block, from the end of its first line to its closing word.</summary>
public static class SolutionFolding
{
    private static readonly (string Opening, string Closing)[] Blocks =
        [("Project(", "EndProject"), ("ProjectSection(", "EndProjectSection"), ("Global", "EndGlobal"), ("GlobalSection(", "EndGlobalSection")];

    public static IReadOnlyList<FoldRegion> Find(string text)
    {
        var regions = new List<FoldRegion>();
        var open = new Stack<(int Start, int Line, string Closing)>();
        for (int start = 0, number = 0; start < text.Length; number++)
        {
            var length = text.AsSpan(start).IndexOf('\n');
            var end = length < 0 ? text.Length : start + length;
            var line = text.AsSpan(start, end - start).Trim();
            foreach (var (opening, closing) in Blocks)
            {
                if (line.SequenceEqual(closing))
                {
                    // A block that was never closed, in a file being edited or merged, is given up with the one around it.
                    while (open.TryPop(out var block))
                    {
                        if (block.Closing != closing) continue;
                        // Most projects are only their first line and the closing word, with nothing in between to hide.
                        if (number > block.Line + 1) regions.Add(new(block.Start, start + text.AsSpan(start, end - start).TrimEnd().Length, "…"));
                        break;
                    }
                }
                else if (opening[^1] == '(' ? line.StartsWith(opening) : line.SequenceEqual(opening))
                    open.Push((start + text.AsSpan(start, end - start).TrimEnd().Length, number, closing));
            }
            start = end + 1;
        }
        regions.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return regions;
    }
}
