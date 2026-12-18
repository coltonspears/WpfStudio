using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Wpf.XamlLocalise;

/// <summary>A text to move and the resource name it moves to.</summary>
public sealed record XamlLocaliseMove(XamlLocaliseFinding Finding, string Key);

/// <summary>
/// The edits that move a batch of XAML texts to a .resx: each XAML file with its texts replaced by <c>{x:Static}</c> reads of
/// the generated class, and the .resx with the new entries. Every edit is made on the text the findings were scanned from,
/// so the caller hands that text in and compares it with the file before anything is written.
/// </summary>
public static partial class XamlLocalisePlan
{
    private readonly record struct Edit(int Start, int Length, string Text, int Order);

    /// <summary>
    /// <paramref name="text"/> with every move applied: attribute values become <c>{x:Static p:Class.Key}</c>; element and
    /// property-element text becomes that attribute on the element, which is otherwise left as it is. The root element gets
    /// the namespace declaration for the class only when none maps it, exactly as Move to resource adds it.
    /// </summary>
    public static string Rewrite(string text, IReadOnlyList<XamlLocaliseMove> moves, ResourceClassReference target, string xamlAssembly)
    {
        var movable = moves.Where(move => move.Finding.CanMove).ToArray();
        if (movable.Length == 0) return text;
        var document = XamlPropertySourceDocument.Parse(text);
        int rootMarker = document.Elements[0].CloseMarkerStart;
        var (withNamespace, xPrefix, prefix) = EnsureNamespace(text, rootMarker, target, xamlAssembly);
        int shift = withNamespace.Length - text.Length;
        int Map(int offset) => offset >= rootMarker ? offset + shift : offset;

        var edits = new List<Edit>();
        int order = 0;
        foreach (var (finding, key) in movable)
        {
            var property = ResxClassGenerator.PropertyName(key) ?? key;
            var reference = $"{{{xPrefix}:Static {prefix}:{target.ClassName}.{property}}}";
            if (finding.Shape is XamlLocaliseShape.Attribute or XamlLocaliseShape.SetterValue)
            {
                edits.Add(new(Map(finding.Replace.Start), finding.Replace.Length, reference, order++));
                continue;
            }
            edits.Add(new(Map(finding.InsertAt), 0, $"{finding.Separator}{finding.AttributeName}=\"{reference}\"", order++));
            edits.Add(new(Map(finding.Replace.Start), finding.Replace.Length, finding.ReplaceWith, order++));
        }
        // From the end, so earlier offsets hold; at one offset the edit planned first ends up first.
        var builder = new StringBuilder(withNamespace);
        foreach (var edit in edits.OrderByDescending(edit => edit.Start).ThenByDescending(edit => edit.Order))
            builder.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
        return builder.ToString();
    }

    /// <summary>
    /// The text with the declarations <see cref="ResourceReferenceRewriter.RewriteXaml"/> would add for the class, inserted
    /// before the root start tag's closing marker, and the prefixes to use. The rewriter is asked for a reference at that
    /// marker and its reference is taken out again, so the choice of prefix (reusing a mapping, avoiding one an inner element
    /// redeclares) is made in one place for both commands.
    /// </summary>
    private static (string Text, string XPrefix, string Prefix) EnsureNamespace(string text, int rootMarker, ResourceClassReference target, string xamlAssembly)
    {
        var probe = ResourceReferenceRewriter.RewriteXaml(text, new TextSpan(rootMarker, 0), target, "_", xamlAssembly);
        int end = probe.IndexOf('}', rootMarker) + 1;
        var match = ReferencePattern().Match(probe, rootMarker, end - rootMarker);
        if (!match.Success) throw new InvalidOperationException("The namespace for the resource class could not be declared.");
        return (probe.Remove(rootMarker, end - rootMarker), match.Groups[1].Value, match.Groups[2].Value);
    }

    /// <summary>
    /// The .resx text with an entry for each name and text, in order, skipping a name it already holds with the same text. A
    /// name it holds with another text throws, since the plan was made against an older .resx.
    /// </summary>
    public static string AddEntries(string resxText, IEnumerable<(string Key, string Value)> entries)
    {
        var text = resxText;
        var file = ResxFile.Parse(text);
        foreach (var (key, value) in entries)
        {
            if (file.Find(key) is { } existing)
            {
                if (existing.IsString && existing.Value == value) continue;
                throw new InvalidOperationException($"{key} is already in the .resx with another value. Scan again.");
            }
            text = ResxEdits.Add(file, key, value);
            file = ResxFile.Parse(text);
        }
        return text;
    }

    [GeneratedRegex(@"\G\{([\w.-]+):Static ([\w.-]+):")]
    private static partial Regex ReferencePattern();
}
