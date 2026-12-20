using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Search;

/// <summary>
/// What Replace in files puts in place of each match: <paramref name="Replacement"/> as typed, or, for a regular
/// expression, with <c>$1</c>, <c>${name}</c> and <c>$$</c> expanded. <paramref name="PreserveCase"/> gives the new text the
/// case of the text it replaces when that is all capitals, all lower case or capitalized.
/// </summary>
public sealed record ReplaceRequest(Regex Pattern, string Replacement, bool UseRegex, bool PreserveCase = false);

/// <summary>A file a replace changes: its text before and after, and how many matches were replaced.</summary>
public sealed record FileReplacement(string Path, string Before, string After, int Count);

/// <summary>
/// Replace in files over the results of a search. Nothing here writes: it works out each file's new text from the text the
/// file holds now, and only for a file that still holds the text the search read.
/// </summary>
public static class TextReplace
{
    /// <summary>The text that replaces one match.</summary>
    public static string Expand(Match match, ReplaceRequest request)
    {
        var text = request.UseRegex ? match.Result(request.Replacement) : request.Replacement;
        return request.PreserveCase ? WithCaseOf(match.Value, text) : text;
    }

    /// <summary>
    /// <paramref name="text"/> in the case of <paramref name="model"/>: all capitals, all lower case, or a capital first
    /// letter. A model of mixed case, or without letters, leaves the text as it is.
    /// </summary>
    public static string WithCaseOf(string model, string text)
    {
        if (text.Length == 0 || !model.Any(char.IsLetter)) return text;
        bool anyUpper = model.Any(char.IsUpper), anyLower = model.Any(char.IsLower);
        if (anyUpper && !anyLower) return text.ToUpperInvariant();
        if (anyLower && !anyUpper) return text.ToLowerInvariant();
        var firstLetter = model.First(char.IsLetter);
        if (char.IsUpper(firstLetter) && model.SkipWhile(character => !char.IsLetter(character)).Skip(1).All(character => !char.IsUpper(character)))
            return char.ToUpperInvariant(text[0]) + text[1..];
        return text;
    }

    /// <summary>
    /// The edits that replace the matches on the given lines of <paramref name="text"/>. Each line is matched again, as the
    /// search matched it, so <c>$1</c> sees its groups; a line whose text is no longer what the search found is left alone.
    /// </summary>
    public static List<TextEdit> EditsFor(string text, IEnumerable<LineMatch> lines, ReplaceRequest request)
    {
        var edits = new List<TextEdit>();
        foreach (var line in lines)
        {
            if (line.LineStart < 0 || line.LineStart + line.Text.Length > text.Length
                || string.CompareOrdinal(text, line.LineStart, line.Text, 0, line.Text.Length) != 0) continue;
            Match match;
            try
            {
                match = request.Pattern.Match(line.Text);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }
            for (; match.Success; match = match.NextMatch())
                if (match.Length > 0) edits.Add(new TextEdit(line.LineStart + match.Index, match.Length, Expand(match, request)));
        }
        return edits;
    }

    /// <summary>
    /// The new text of a file the search found matches in, or null when the file's <paramref name="current"/> text is not the
    /// text the search read: it changed since, and replacing in it would put text where the user did not see a match.
    /// </summary>
    public static FileReplacement? Replace(FileMatches found, string current, ReplaceRequest request)
    {
        if (TextSearch.HashOf(current) != found.TextHash) return null;
        var edits = EditsFor(current, found.Lines, request);
        return new FileReplacement(found.Path, current, WorkspaceEditTransaction.ApplyTextEdits(current, edits), edits.Count);
    }

    /// <summary>
    /// Files a replace never writes even when a search finds text in them: generated sources (<c>*.g.cs</c>,
    /// <c>*.g.i.cs</c>, <c>*.Designer.cs</c>, <c>*.AssemblyInfo.cs</c>) and anything under a <c>bin</c> or <c>obj</c> folder.
    /// Editing them is undone by the next build. <paramref name="relativePath"/> is the path from the workspace folder, so
    /// a workspace that itself lies under a folder named bin is not taken for build output.
    /// </summary>
    public static bool IsGenerated(string relativePath)
    {
        var name = Path.GetFileName(relativePath);
        if (name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase))
            return true;
        var parts = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Take(parts.Length - 1).Any(part => part.Equals("obj", StringComparison.OrdinalIgnoreCase) || part.Equals("bin", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"Replace “Foo” with “Bar”", shortened to keep a title on one line.</summary>
    public static string Describe(string find, string replacement)
    {
        static string Short(string text) => text.Length > 40 ? text[..39] + "…" : text;
        return new StringBuilder("Replace “").Append(Short(find)).Append("” with “").Append(Short(replacement)).Append('”').ToString();
    }

    /// <summary>
    /// The review's note that files not open in a tab are written as soon as the replace is applied, and that Undo last
    /// workspace edit does not bring them back; null when there are none.
    /// </summary>
    public static string? SavedAtOnceNote(int closedFiles) => closedFiles <= 0 ? null
        : $"{(closedFiles == 1 ? "1 file that is not open is" : $"{closedFiles} files that are not open are")} saved to disk at once. "
          + "Undo last workspace edit does not bring them back: use Git, or replace back.";
}
