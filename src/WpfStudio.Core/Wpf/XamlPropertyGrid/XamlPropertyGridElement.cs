using System.Xml;
using System.Xml.Linq;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Wpf.XamlPropertyGrid;

/// <summary>An attribute as written in the start tag: its name, its decoded value, and where its name and value sit in the text.</summary>
public sealed record XamlPropertyGridAttribute(string Name, string Value, int Start, int End, int ValueStart, int ValueEnd);

/// <summary>A property set with element syntax, such as <c>&lt;Button.Background&gt;</c>: <see cref="Member"/> is the name a row shows.</summary>
public sealed record XamlPropertyGridPropertyElement(string Name, string Member, int Start);

/// <summary>The object element that holds the edited one, with the rows and columns a Grid declares (at least one of each).</summary>
public sealed record XamlPropertyGridParent(string Name, string LocalName, string NamespaceUri, int Start, int RowCount, int ColumnCount)
{
    public bool IsPresentation(string localName) => LocalName == localName && NamespaceUri == XamlPropertyGridReader.Presentation;
}

/// <summary>
/// One object element of a XAML file as the property editor reads it. <see cref="StartTag"/> is the start tag's exact text, which an edit
/// compares with the document before it writes, so a change made underneath is noticed instead of written at a stale offset.
/// </summary>
public sealed record XamlPropertyGridElement(
    string Name, string LocalName, string NamespaceUri, string? XName, int Start, int StartTagEnd, string StartTag, IReadOnlyList<int> Path,
    IReadOnlyList<XamlPropertyGridAttribute> Attributes, IReadOnlyList<XamlPropertyGridPropertyElement> PropertyElements, bool HasContent,
    XamlPropertyGridParent? Parent, int? PreviousStart, int? NextStart, bool IsInPropertyElement = false, string? PresentationPrefix = "")
{
    /// <summary>
    /// How an attached property of a WPF owner is spelled on this element: "Grid.Row" when the presentation namespace is the default one,
    /// "p:Grid.Row" when it is bound to the prefix p; null when it is not in scope at all.
    /// </summary>
    public string? Attached(string ownerAndMember) => PresentationPrefix switch { null => null, "" => ownerAndMember, var prefix => prefix + ":" + ownerAndMember };

    public bool IsPresentation => NamespaceUri == XamlPropertyGridReader.Presentation;
    /// <summary>"Button", or "Button · OkButton" when it has a name.</summary>
    public string Title => XName is { Length: > 0 } name ? $"{Name} · {name}" : Name;
    public XamlPropertyGridAttribute? Attribute(string name) => Attributes.FirstOrDefault(attribute => attribute.Name == name);
}

/// <summary>The element read, or why there is none.</summary>
public sealed record XamlPropertyGridRead(XamlPropertyGridElement? Element, string? Error);

/// <summary>Finds the object element at the caret, or at a known start, and reads what the property editor needs from it.</summary>
public static class XamlPropertyGridReader
{
    internal const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    internal const string Language = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The innermost object element whose tags contain <paramref name="offset"/>. Property elements stand for the object that owns them.</summary>
    public static XamlPropertyGridRead ReadAt(string text, int offset)
    {
        if (!TryParse(text, out var document, out var error)) return new(null, error);
        offset = Math.Clamp(offset, 0, text.Length);
        var objects = document!.Elements.Where(element => !IsPropertyElement(element)).ToArray();
        var inside = objects.LastOrDefault(element => element.Start <= offset && offset < element.End);
        // The caret just after a closing '>' is still "on" that element, unless another one starts right there.
        var ended = objects.LastOrDefault(element => element.End == offset);
        if (ended is not null && (inside is null || inside.Start != offset && inside.Start < ended.Start)) inside = ended;
        return inside is null ? new(null, "Put the caret in an element's tag or content, then open Element properties.") : new(Read(text, inside), null);
    }

    /// <summary>The object element that starts at <paramref name="start"/>; null with a reason when none does.</summary>
    public static XamlPropertyGridRead ReadElement(string text, int start)
    {
        if (!TryParse(text, out var document, out var error)) return new(null, error);
        var element = document!.Elements.FirstOrDefault(candidate => candidate.Start == start && !IsPropertyElement(candidate));
        return element is null ? new(null, "No element starts there any more.") : new(Read(text, element), null);
    }

    /// <summary>
    /// The element at the same place in the tree (by child positions) as <paramref name="earlier"/>, when it still has the same name: how an element is
    /// found again after text before it changed.
    /// </summary>
    public static XamlPropertyGridElement? Relocate(string text, XamlPropertyGridElement earlier)
    {
        if (!TryParse(text, out var document, out _)) return null;
        var roots = document!.Elements.Where(element => element.Parent is null).ToArray();
        if (earlier.Path.Count == 0 || roots.Length != 1) return null;
        var current = roots[0];
        foreach (var index in earlier.Path.Skip(1))
        {
            var children = current.Children.ToArray();
            if (index < 0 || index >= children.Length) return null;
            current = children[index];
        }
        return current.Name == earlier.Name && !IsPropertyElement(current) ? Read(text, current) : null;
    }

    /// <summary>
    /// The text and offset to ask XAML completion for every property of <paramref name="element"/>: its start tag reduced to the name and
    /// namespace declarations (completion leaves out the attributes already written), the caret after the name. Null when the text changed.
    /// </summary>
    public static (string Text, int Position)? MemberQuery(string text, XamlPropertyGridElement element)
    {
        if (!TryParse(text, out var document, out _)) return null;
        var source = document!.Elements.FirstOrDefault(candidate => candidate.Start == element.Start);
        if (source is null || text[source.Start..source.StartTagEnd] != element.StartTag) return null;
        var declarations = string.Concat(source.Attributes.Where(attribute => attribute.Xml.IsNamespaceDeclaration).Select(attribute => " " + text[attribute.Start..attribute.End]));
        return (text[..source.NameEnd] + "  " + declarations + text[source.CloseMarkerStart..], source.NameEnd + 1);
    }

    internal static bool TryParse(string text, out XamlPropertySourceDocument? document, out string? error)
    {
        document = null;
        error = null;
        try
        {
            document = XamlPropertySourceDocument.Parse(text);
            return true;
        }
        catch (XmlException exception)
        {
            error = exception.LineNumber > 0
                ? $"The XAML is not well formed at line {exception.LineNumber}: {exception.Message} Fix it, then try again."
                : $"The XAML is not well formed: {exception.Message} Fix it, then try again.";
            return false;
        }
    }

    private static bool IsPropertyElement(SourceElement element) => element.Xml.Name.LocalName.Contains('.');

    private static XamlPropertyGridElement Read(string text, SourceElement element)
    {
        var attributes = element.Attributes.Where(attribute => !attribute.Xml.IsNamespaceDeclaration)
            .Select(attribute => new XamlPropertyGridAttribute(attribute.Name, attribute.Xml.Value, attribute.Start, attribute.End, attribute.ValueStart, attribute.ValueEnd)).ToArray();
        var xName = element.Xml.Attribute(XName.Get("Name", Language))?.Value ?? element.Xml.Attribute("Name")?.Value;
        var propertyElements = element.Children.Where(IsPropertyElement).Select(child =>
        {
            var local = child.Xml.Name.LocalName;
            var dot = local.IndexOf('.');
            // Owner.Member under its own type names the member; another owner is an attached property and keeps its owner.
            var member = local[..dot] == element.Xml.Name.LocalName && child.Xml.Name.Namespace == element.Xml.Name.Namespace ? local[(dot + 1)..] : local;
            return new XamlPropertyGridPropertyElement(child.Name, member, child.Start);
        }).ToArray();
        var hasContent = element.Children.Any(child => !IsPropertyElement(child))
            || element.Parts.Any(part => part.Kind is XamlPropertySourceDocument.PartKind.CData
                || part.Kind == XamlPropertySourceDocument.PartKind.Text && !text.AsSpan(part.Start, part.End - part.Start).IsWhiteSpace());

        var parent = element.Parent;
        while (parent is not null && IsPropertyElement(parent)) parent = parent.Parent;
        var siblings = element.Parent?.Children.Where(child => !IsPropertyElement(child)).ToArray() ?? [];
        var position = Array.IndexOf(siblings, element);
        return new(element.Name, element.Xml.Name.LocalName, element.Xml.Name.NamespaceName, xName, element.Start, element.StartTagEnd,
            text[element.Start..element.StartTagEnd], PathOf(element), attributes, propertyElements, hasContent, parent is null ? null : ReadParent(parent),
            position > 0 ? siblings[position - 1].Start : null, position >= 0 && position < siblings.Length - 1 ? siblings[position + 1].Start : null,
            element.Parent is { } direct && IsPropertyElement(direct), PresentationPrefixOf(element.Xml));
    }

    /// <summary>"" when the presentation namespace is the default one at the element, else the prefix bound to it, or null.</summary>
    private static string? PresentationPrefixOf(XElement element)
        => element.GetDefaultNamespace().NamespaceName == Presentation ? "" : element.GetPrefixOfNamespace(Presentation);

    private static XamlPropertyGridParent ReadParent(SourceElement parent)
    {
        int Count(string definitions, string definition)
        {
            if (parent.Xml.Attribute(definitions) is { } shorthand)
                return Math.Max(1, shorthand.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length);
            var property = parent.Xml.Elements().FirstOrDefault(child => child.Name.LocalName == parent.Xml.Name.LocalName + "." + definitions);
            return Math.Max(1, property?.Elements().Count(child => child.Name.LocalName == definition) ?? 0);
        }
        var isGrid = parent.Xml.Name.LocalName == "Grid" && parent.Xml.Name.NamespaceName == Presentation;
        return new(parent.Name, parent.Xml.Name.LocalName, parent.Xml.Name.NamespaceName, parent.Start,
            isGrid ? Count("RowDefinitions", "RowDefinition") : 1, isGrid ? Count("ColumnDefinitions", "ColumnDefinition") : 1);
    }

    private static IReadOnlyList<int> PathOf(SourceElement element)
    {
        var path = new List<int>();
        for (var current = element; current is not null; current = current.Parent)
            path.Add(current.Parent is null ? 0 : current.Parent.Children.ToList().IndexOf(current));
        path.Reverse();
        return path;
    }
}
