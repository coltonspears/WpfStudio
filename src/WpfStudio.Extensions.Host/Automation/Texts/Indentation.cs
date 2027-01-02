using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// Moves lines to the right and to the left.
/// </summary>
internal static class Indentation
{
    /// <summary>
    /// Moves every line between two places.
    /// </summary>
    /// <param name="document">The text.</param>
    /// <param name="from">A place in the first or last line.</param>
    /// <param name="to">A place in the other.</param>
    /// <param name="steps">How many steps to the right, or to the left below 0.</param>
    public static void Change(TextDocumentAutomation document, int from, int to, int steps)
    {
        var lines = document.Lines;
        var edits = new List<DocumentEdit>();
        for (var line = lines.LineOf(Math.Min(from, to)); line <= lines.LineOf(Math.Max(from, to)); line++)
        {
            var start = lines.StartOf(line);
            if (steps > 0 && lines.EndOf(line) > start)
            {
                edits.Add(new DocumentEdit(start, 0, new string(' ', steps * document.IndentSize)));
            }
            else if (steps < 0 && SpaceIn(lines.Text[start..lines.EndOf(line)], -steps * document.IndentSize, document.TabSize) is > 0 and var space)
            {
                edits.Add(new DocumentEdit(start, space, ""));
            }
        }

        document.Document.Edit(edits);
    }

    // How many characters at the start of a line make up a width, where a tab is as wide as it is shown.
    private static int SpaceIn(string line, int width, int tabSize)
    {
        var (count, seen) = (0, 0);
        while (count < line.Length && seen < width && line[count] is ' ' or '\t')
        {
            seen += line[count] == '\t' ? tabSize : 1;
            count++;
        }

        return count;
    }
}
