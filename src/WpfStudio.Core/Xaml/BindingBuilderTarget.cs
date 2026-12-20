using System.Text;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Core.Wpf;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Xaml;

/// <summary>A keyed resource the binding can reach: its key, the local name of its element (<c>BooleanToVisibilityConverter</c>) and the file it is in, null for this one.</summary>
public sealed record BindingBuilderResource(string Key, string Type, string? File = null)
{
    /// <summary>Whether it reads as a value converter: its element type ends in "Converter", or is one of <paramref name="converterTypes"/>.</summary>
    public bool IsConverter(IReadOnlySet<string>? converterTypes = null) =>
        Type.EndsWith("Converter", StringComparison.Ordinal) || converterTypes?.Contains(Type) == true;
}

/// <summary>What <see cref="BindingBuilderTarget.Read"/> found, or why it found nothing.</summary>
public sealed record BindingBuilderRead(BindingBuilderTarget? Target, string? Error);

/// <summary>
/// The attribute whose value the binding builder edits, and what the form offers around it: the names in the element's namescope, its
/// ancestors (for FindAncestor), whether it sits in a template, the keyed resources of this file it can reach and whether anything above it
/// sets a DataContext. <see cref="StartTag"/> is the element's start tag as read, so a write can check the document still has it.
/// </summary>
public sealed record BindingBuilderTarget(
    string Element, string ElementLocalName, string ElementNamespace, int ElementStart, string StartTag,
    string Attribute, int ValueStart, int ValueEnd, char Quote, string Value, BindingBuilderMarkup? Binding,
    IReadOnlyList<string> Names, IReadOnlyList<string> Ancestors, bool InTemplate, IReadOnlyList<BindingBuilderResource> Resources, bool HasDataContext)
{
    public const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public const string Language = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string Design = "http://schemas.microsoft.com/expression/blend/2008";
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly HashSet<string> Templates = new(StringComparer.Ordinal) { "ControlTemplate", "DataTemplate", "HierarchicalDataTemplate", "ItemsPanelTemplate" };

    /// <summary>Elements that hold others without being their ancestors at run time.</summary>
    private static readonly HashSet<string> NotAncestors = new(StringComparer.Ordinal)
        { "Style", "Setter", "ResourceDictionary", "Trigger", "DataTrigger", "MultiTrigger", "MultiDataTrigger", "EventTrigger", "Storyboard", "VisualStateGroup", "VisualState" };

    /// <summary>The bound property's name: <c>Text</c>, or <c>Row</c> for <c>Grid.Row</c>.</summary>
    public string Property => Attribute[(Attribute.LastIndexOf('.') + 1)..];
    /// <summary>The type that declares the property as written: the element's own local name, or <c>Grid</c> for <c>Grid.Row</c>.</summary>
    public string PropertyOwner => Attribute.Contains('.') ? Attribute[(Attribute.IndexOf(':') + 1)..Attribute.LastIndexOf('.')] : ElementLocalName;
    /// <summary>Whether the owner is a WPF type, so its defaults can be looked up: no prefix on an attached owner, a WPF element otherwise.</summary>
    public bool PropertyOwnerIsPresentation => Attribute.Contains('.') ? !Attribute.Contains(':') && ElementNamespace == Presentation : ElementNamespace == Presentation;
    /// <summary>
    /// How the element spells WPF's namespace: empty where it is the default namespace, <c>p:</c> where only <c>xmlns:p</c> declares it. A binding,
    /// RelativeSource or StaticResource the builder writes takes this prefix, or WPF cannot resolve the extension.
    /// </summary>
    public string PresentationPrefix { get; init; } = "";
    /// <summary>"TextBox.Text", or "Grid.Row on Button" for an attached property.</summary>
    public string Title => Attribute.Contains('.') ? $"{Attribute} on {Element}" : $"{Element}.{Attribute}";

    /// <summary>The attribute at <paramref name="caret"/> (its value, or its name) in a start tag of <paramref name="text"/>, or why it cannot hold a binding.</summary>
    public static BindingBuilderRead Read(string text, int caret)
    {
        XamlPropertySourceDocument document;
        try
        {
            document = XamlPropertySourceDocument.Parse(text);
        }
        catch (XmlException exception)
        {
            return new(null, exception.LineNumber > 0
                ? $"The XAML is not well formed at line {exception.LineNumber}: {exception.Message} Fix it, then try again."
                : $"The XAML is not well formed: {exception.Message} Fix it, then try again.");
        }
        caret = Math.Clamp(caret, 0, text.Length);
        foreach (var element in document.Elements)
        foreach (var attribute in element.Attributes)
        {
            if (caret < attribute.Start || caret > attribute.ValueEnd) continue;
            if (attribute.Xml.IsNamespaceDeclaration) return new(null, "A namespace declaration cannot hold a binding.");
            var ns = attribute.Xml.Name.NamespaceName;
            if (ns == Language) return new(null, $"{attribute.Name} is a XAML directive and cannot hold a binding.");
            if (ns is Design or Compatibility) return new(null, $"{attribute.Name} is read only by the designer and cannot hold a binding.");
            if (element.Xml.Name.LocalName.Contains('.')) return new(null, "Put the caret in an attribute of an element, not of a property element.");
            if (element.Xml.Name.NamespaceName == Presentation && element.Xml.Name.LocalName is "Binding" or "MultiBinding" or "PriorityBinding")
                return new(null, "This binding is written as an element. Edit its attributes in the text.");
            return new(Describe(text, element, attribute), null);
        }
        return new(null, "Put the caret inside an attribute's value, such as Text=\"…\", then choose Edit binding again.");
    }

    /// <summary>
    /// The document with this attribute's value replaced by a binding that asks XAML completion for the members under <paramref name="prefix"/>
    /// (a path such as <c>Customer.Address</c>, or empty for the source itself), and the offset to ask at. <paramref name="sources"/> carries
    /// the source parts (ElementName, RelativeSource, Source) the completion resolves. Null when the prefix would need quoting.
    /// </summary>
    public (string Text, int Position)? PathQuery(string text, BindingBuilderMarkup sources, string prefix)
    {
        if (prefix.Length > 0 && BindingBuilderMarkup.Value(prefix) != prefix) return null;
        if (ValueEnd > text.Length || !text.AsSpan(ElementStart).StartsWith(StartTag, StringComparison.Ordinal)) return null;
        var head = (sources with { Path = null, Name = Binding?.Name ?? PresentationPrefix + "Binding" }).Write()[..^1];
        // A placeholder member after the caret: completion then lists every member, as at "Customer.|".
        var before = Encode(head + (head.Contains(' ') ? ", " : " ") + "Path=" + (prefix.Length > 0 ? prefix + "." : ""));
        var value = before + Encode("a}");
        return (text[..ValueStart] + value + text[ValueEnd..], ValueStart + before.Length);
    }

    /// <summary>The attribute text for <paramref name="value"/> inside this attribute's quotes.</summary>
    public string Encode(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '"' when Quote == '"' => "&quot;",
                '\'' when Quote == '\'' => "&apos;",
                '\n' => "&#10;",
                '\r' => "&#13;",
                '\t' => "&#9;",
                _ => c.ToString(),
            });
        }
        return builder.ToString();
    }

    private static BindingBuilderTarget Describe(string text, SourceElement element, XamlPropertySourceDocument.Attribute attribute)
    {
        var value = attribute.Xml.Value;
        var ancestors = new List<string>();
        bool inTemplate = false, hasDataContext = SetsDataContext(element);
        for (var current = element.Parent; current is not null; current = current.Parent)
        {
            hasDataContext |= SetsDataContext(current);
            if (IsTemplate(current)) inTemplate = true;
            var local = current.Xml.Name.LocalName;
            if (local.Contains('.') || IsTemplate(current) || local.EndsWith("Template", StringComparison.Ordinal) || NotAncestors.Contains(local)) continue;
            ancestors.Add(current.Name);
        }
        return new(element.Name, element.Xml.Name.LocalName, element.Xml.Name.NamespaceName, element.Start, text[element.Start..element.StartTagEnd],
            attribute.Name, attribute.ValueStart, attribute.ValueEnd, attribute.Quote, value, BindingBuilderMarkup.Parse(value),
            NamesInScope(element), ancestors, inTemplate, ResourcesInScope(element), hasDataContext)
        { PresentationPrefix = PrefixOf(element.Xml) };
    }

    /// <summary>The prefix WPF's namespace has on <paramref name="element"/>: none as the default namespace (or when nothing declares it), else <c>p:</c>.</summary>
    private static string PrefixOf(XElement element) =>
        element.GetDefaultNamespace().NamespaceName != Presentation && element.GetPrefixOfNamespace(Presentation) is { Length: > 0 } prefix ? prefix + ":" : "";

    private static bool IsTemplate(SourceElement element) => element.Xml.Name.NamespaceName == Presentation && Templates.Contains(element.Xml.Name.LocalName);

    /// <summary>A DataContext, d:DataContext or a typed DataTemplate gives the path completion a type to work from.</summary>
    private static bool SetsDataContext(SourceElement element) =>
        element.Xml.Attribute("DataContext") is not null || element.Xml.Attribute(XName.Get("DataContext", Design)) is not null
        || element.Xml.Elements().Any(child => child.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal))
        || element.Xml.Name.LocalName is "DataTemplate" or "HierarchicalDataTemplate" && element.Xml.Attribute("DataType") is not null;

    /// <summary>
    /// The names ElementName can reach: those of the element's own namescope (the template it is in, or the file), then, from a data template,
    /// those of the scopes around it, which WPF also searches. Names inside other templates are left out.
    /// </summary>
    private static IReadOnlyList<string> NamesInScope(SourceElement element)
    {
        var names = new List<string>();
        var scope = Scope(element);
        while (true)
        {
            Collect(scope, names, isScope: true);
            if (!IsTemplate(scope) || scope.Xml.Name.LocalName is "ControlTemplate" or "ItemsPanelTemplate" || scope.Parent is null) break;
            scope = Scope(scope);
        }
        return [.. names.Distinct(StringComparer.Ordinal)];

        static SourceElement Scope(SourceElement element)
        {
            var current = element.Parent;
            while (current is not null && !IsTemplate(current) && current.Parent is not null) current = current.Parent;
            return current ?? element;
        }

        static void Collect(SourceElement element, List<string> names, bool isScope)
        {
            if (!isScope && IsTemplate(element)) return;
            var name = element.Xml.Attribute(XName.Get("Name", Language))?.Value
                ?? (element.Xml.Name.NamespaceName == Presentation || element.Xml.Name.NamespaceName.StartsWith("clr-namespace:", StringComparison.Ordinal)
                    ? element.Xml.Attribute("Name")?.Value : null);
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
            foreach (var child in element.Children) Collect(child, names, isScope: false);
        }
    }

    /// <summary>
    /// The keyed resources above the element in this file, nearest dictionary first, a key declared nearer hiding the same key further out.
    /// An element's own resources are left out: StaticResource on its attributes cannot reach them.
    /// </summary>
    private static IReadOnlyList<BindingBuilderResource> ResourcesInScope(SourceElement element)
    {
        var resources = new List<BindingBuilderResource>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var current = element.Parent; current is not null; current = current.Parent)
        {
            if (current.Xml.Name.LocalName.Contains('.')) continue;
            if (current.Parent is null && current.Xml.Name.LocalName == "ResourceDictionary") Add(current);
            foreach (var holder in current.Children.Where(child => child.Xml.Name.LocalName == current.Xml.Name.LocalName + ".Resources"))
            {
                Add(holder);
                foreach (var dictionary in holder.Children.Where(child => child.Xml.Name.LocalName == "ResourceDictionary")) Add(dictionary);
            }
        }
        return resources;

        void Add(SourceElement dictionary)
        {
            foreach (var child in dictionary.Children)
            {
                var key = child.Xml.Attribute(XName.Get("Key", Language))?.Value;
                if (string.IsNullOrWhiteSpace(key) || key.StartsWith('{') || !keys.Add(key)) continue;
                resources.Add(new(key, child.Xml.Name.LocalName));
            }
        }
    }
}
