using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Text;

/// <summary>
/// Turns the source of a documentation comment into words to read.
/// </summary>
public static partial class DocumentationText
{
    /// <summary>
    /// The parts of <paramref name="comment"/>, a comment with its slashes. One that is not well-formed, as while it is being written,
    /// comes back as it stands, without the slashes.
    /// </summary>
    public static IReadOnlyList<DocumentationPart> Read(string comment)
    {
        var body = Slashes().Replace(comment, "").ReplaceLineEndings("\n");

        try
        {
            var root = XElement.Parse($"<doc>{body}</doc>", LoadOptions.PreserveWhitespace);

            return
            [
                .. root
                    .Nodes()
                    .Select(PartOf)
                    .Where(part => part.Text.Length > 0),
            ];
        }
        catch (XmlException)
        {
            return [new DocumentationPart("", body.Trim())];
        }
    }

    private static DocumentationPart PartOf(XNode node) =>
        node is XElement element
            ? new DocumentationPart(LabelOf(element), WordsOf(element))
            : new DocumentationPart("", WordsOf([node]));

    private static string WordsOf(XElement element) => element.Name.LocalName switch
    {
        "inheritdoc" when ReferenceOf(element).Length > 0 => $"Has the documentation of {ReferenceOf(element)}.",
        "inheritdoc"                                      => "Has the documentation of what it overrides or implements.",
        "exception" when !HasWords(element)               => ReferenceOf(element),
        "see" or "seealso"                                => WordsOf([element]),
        _                                                 => WordsOf(element.Nodes()),
    };

    private static string LabelOf(XElement element) => element.Name.LocalName switch
    {
        "summary" or "inheritdoc" => "",
        "param" or "typeparam"    => element.Attribute("name")?.Value ?? "",
        "exception"               => HasWords(element) ? "Throws " + ReferenceOf(element) : "Throws",
        "seealso"                 => "See also",
        var name                  => char.ToUpperInvariant(name.First()) + name[1..],
    };

    private static bool HasWords(XElement element) => WordsOf(element.Nodes()).Length > 0;

    private static string ReferenceOf(XElement element) => ShortName(element.Attribute("cref")?.Value);

    private static string WordsOf(IEnumerable<XNode> nodes)
    {
        var words = new StringBuilder();
        Append(words, nodes);

        var paragraphs = words
            .ToString()
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        return string.Join("\n", paragraphs);
    }

    private static void Append(StringBuilder words, IEnumerable<XNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is XText text)
            {
                words.Append(WhiteSpace().Replace(text.Value, " "));
            }
            else if (node is XElement element)
            {
                Append(words, element);
            }
        }
    }

    private static void Append(StringBuilder words, XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "paramref" or "typeparamref":
                words.Append(element.Attribute("name")?.Value);
                break;

            case "see" or "seealso" when !HasWords(element):
                words.Append(element.Attribute("langword")?.Value ?? element.Attribute("href")?.Value ?? ReferenceOf(element));
                break;

            case "code":
                words.Append('\n').Append(element.Value).Append('\n');
                break;

            case "br":
                words.Append('\n');
                break;

            case "para" or "item":
                words.Append('\n');
                Append(words, element.Nodes());
                words.Append('\n');
                break;

            default:
                Append(words, element.Nodes());
                break;
        }
    }

    // T:System.Collections.Generic.List{T}.Add(T) is read as Add.
    private static string ShortName(string? reference)
    {
        var name = (reference ?? "").Split('(').First();
        var generic = name.LastIndexOf('{');
        var dot = name.EndsWith('}') && generic >= 0
            ? name.LastIndexOf('.', generic)
            : name.LastIndexOf('.');

        return name[(Math.Max(dot, name.IndexOf(':')) + 1)..]
            .Replace('{', '<')
            .Replace('}', '>');
    }

    [GeneratedRegex(@"^[ \t]*///[ \t]?", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Slashes();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhiteSpace();
}
