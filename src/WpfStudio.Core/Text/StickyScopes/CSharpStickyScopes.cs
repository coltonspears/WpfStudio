using System.Runtime.CompilerServices;

namespace WpfStudio.Core.Text.StickyScopes;

/// <summary>
/// The scopes sticky scroll pins in C#: every block in braces that spans lines (namespaces, types, members, local functions,
/// lambdas, statements) and each #region. They come from the brace structure <see cref="CSharpFolding"/> already finds, read
/// through <see cref="CSharpFoldingCache"/>, so folding and the strip read one version of a file once between them.
/// A file-scoped namespace is not a scope: it would take a pinned line in every file and say nothing the tab does not.
/// </summary>
public static class CSharpStickyScopes
{
    /// <summary>How far up a declaration written over several lines is followed to the line that names it.</summary>
    private const int LongestHeader = 8;

    public static StickyScopeList Build(string text) => Build(text, CSharpFoldingCache.Find(text));

    public static StickyScopeList Build(string text, IReadOnlyList<FoldRegion> folds)
    {
        var lines = new LineStarts(text);
        var ranges = new List<(int, int)>(folds.Count);
        foreach (var fold in folds)
        {
            if (fold.Start >= text.Length || fold.End <= fold.Start) continue;
            // A brace block starts at its "{" or, for a brace on a line of its own, at the end of the line above; a region at its "#".
            // Comments, documentation and using groups fold too, but name nothing.
            char first = text[fold.Start];
            bool region = first == '#';
            if (!region && first != '{' && !char.IsWhiteSpace(first)) continue;
            int header = lines.LineOf(fold.Start), end = lines.LineOf(fold.End - 1);
            if (!region) header = DeclarationStart(lines, header);
            if (lines.Line(header).Trim().SequenceEqual("{")) continue; // A bare block: its header line would say nothing.
            ranges.Add((header, end));
        }
        return StickyScopeList.Build(ranges);
    }

    /// <summary>
    /// The line a declaration written over several lines starts on: from a line that closes a parenthesis opened above (the end of
    /// a parameter list) or continues one (a base list, a constraint), up to the line that balances it. Attributes, comments and
    /// blank lines end the walk, so the header is the declaration itself and not the attribute above it.
    /// </summary>
    private static int DeclarationStart(LineStarts lines, int line)
    {
        int balance = 0;
        for (int step = 0; step < LongestHeader && line > 1; step++)
        {
            var current = lines.Line(line).Trim();
            balance += current.Count('(') - current.Count(')');
            if (balance >= 0 && !current.StartsWith("where ") && !current.StartsWith(":") && !current.StartsWith(",")) break;
            var previous = lines.Line(line - 1).Trim();
            if (previous.IsEmpty || previous.StartsWith("//") || previous.StartsWith("/*") || previous.StartsWith("*") || previous.StartsWith("#") || previous.StartsWith("[")) break;
            if (previous[^1] is ';' or '{' or '}') break;
            line--;
        }
        return line;
    }
}

/// <summary>
/// <see cref="CSharpFolding.Find"/> remembered for the text it read. An editor hands its folding and its sticky scroll the same
/// string until the next edit, so the second to ask gets the first one's answer; a result lives as long as its text does.
/// </summary>
public static class CSharpFoldingCache
{
    private static readonly ConditionalWeakTable<string, IReadOnlyList<FoldRegion>> Results = new();

    public static IReadOnlyList<FoldRegion> Find(string text) => Results.GetValue(text, CSharpFolding.Find);
}
