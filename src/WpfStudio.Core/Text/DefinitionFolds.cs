using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text;

/// <summary>
/// Which regions of a file to fold for an overview of what it declares: the bodies of members, and what stands around them, such as
/// documentation. Types, namespaces and <c>#region</c>s stay open, as their members would go with them.
/// </summary>
public static partial class DefinitionFolds
{
    // "where T : class" is a constraint of a method, and "class" in a comment is no type.
    [GeneratedRegex(@"(?<![:,]\s*)\b(class|struct|interface|record|enum|namespace)\s+[@\w]", RegexOptions.CultureInvariant)]
    private static partial Regex TypeOrNamespace();

    [GeneratedRegex(@"^[ \t]*(//|\#).*$|/\*.*?\*/|""[^""\r\n]*""", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex NoCode();

    /// <param name="text">The C# file.</param>
    /// <param name="regions">Its regions, in the order of the text.</param>
    public static IReadOnlyList<FoldRegion> OfCSharp(string text, IReadOnlyList<FoldRegion> regions)
    {
        var folds = new List<FoldRegion>();
        // Where the last thing ended that a declaration can follow: the brace of its type, or the member before it.
        var follows = 0;
        var memberEnd = 0;
        foreach (var region in regions)
        {
            if (region.Start < memberEnd) continue;
            if (!region.Title.StartsWith('{'))
            {
                if (text[region.Start] != '#') folds.Add(region);
                continue;
            }
            var brace = text.IndexOf('{', region.Start);
            var isContainer = TypeOrNamespace().IsMatch(DeclarationBefore(text, follows, region.Start));
            follows = isContainer ? brace + 1 : region.End;
            if (isContainer) continue;
            folds.Add(region);
            memberEnd = region.End;
        }
        return folds;
    }

    /// <summary>The children of the document's own element.</summary>
    public static IReadOnlyList<FoldRegion> OfXml(IReadOnlyList<FoldRegion> regions)
    {
        var folds = new List<FoldRegion>();
        var rootEnd = -1;
        var childEnd = -1;
        foreach (var region in regions.OrderBy(region => region.Start))
        {
            if (region.Start >= rootEnd)
            {
                rootEnd = region.End;
                childEnd = -1;
            }
            else if (region.Start >= childEnd)
            {
                folds.Add(region);
                childEnd = region.End;
            }
        }
        return folds;
    }

    private static string DeclarationBefore(string text, int from, int end)
    {
        if (from >= end) return "";
        var code = NoCode().Replace(text[from..end], " ");
        // What came before on the way: fields, members with an arrow, the ends of types.
        var last = code.LastIndexOfAny([';', '}']);
        return code[(last + 1)..];
    }
}
