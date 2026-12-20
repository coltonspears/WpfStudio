using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Wpf.HotReload;

/// <summary>How a property's value is written, which decides whether a change to it can be applied live.</summary>
internal enum XamlValueKind
{
    /// <summary>Plain text a type converter reads.</summary>
    Literal,
    /// <summary><c>{x:Null}</c>.</summary>
    Null,
    /// <summary>Any other markup extension: <c>{Binding}</c>, <c>{StaticResource Key}</c> and so on.</summary>
    Markup,
    /// <summary>An event handler name.</summary>
    Event,
    /// <summary>An <c>x:</c> or <c>mc:</c> directive, or the <c>Name</c> attribute: they shape the object graph or code-behind.</summary>
    Directive,
    /// <summary>A property element holding objects rather than text.</summary>
    Complex,
}

internal readonly record struct XamlValue(XamlValueKind Kind, string Text);

/// <summary>One XAML element with what the comparison needs: its identity, its properties as the inspector names them, and its context.</summary>
internal sealed class XamlHotReloadNode
{
    public required int Index { get; init; }
    public required int Start { get; init; }
    public required XName Name { get; init; }
    public required XamlHotReloadNode? Parent { get; init; }
    public List<XamlHotReloadNode> Children { get; } = [];
    /// <summary>Its place among its parent's children.</summary>
    public int SiblingIndex { get; set; }
    /// <summary>The type, or for a property element its <c>Owner.Property</c> name.</summary>
    public string LocalName => Name.LocalName;
    public bool IsPropertyElement => Name.LocalName.Contains('.');
    /// <summary><c>x:Name</c> or <c>Name</c>.</summary>
    public string? Identity { get; set; }
    public string? Key { get; set; }
    public string? ClassName { get; set; }
    /// <summary>Its own direct text, whitespace collapsed as XAML does.</summary>
    public string Text { get; set; } = "";
    /// <summary>The template, style, resources or animation this element belongs to, whose changes always need a restart; null outside one.</summary>
    public XamlHotReloadNode? ContextRoot { get; set; }
    public string? ContextDescription { get; set; }
    /// <summary>Object elements only: attributes and plain-text property elements by property name.</summary>
    public Dictionary<string, XamlValue> Properties { get; } = new(StringComparer.Ordinal);
    public string Signature => field ??= Name.ToString() + "\u0001" + Key;

    /// <summary>The signature with every value and the text: siblings alike in all of these are taken to be the same element.</summary>
    public string StrongSignature => field ??= Signature + "\u0002" + Text + "\u0002"
        + string.Join("\u0003", Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={(int)pair.Value.Kind}:{pair.Value.Text}"));
}

/// <summary>A parsed XAML file for hot reload: elements in document order with positions resolved through a line table.</summary>
internal sealed class XamlHotReloadTree
{
    public const int MaximumLength = 8 * 1024 * 1024;
    public const string Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    public const string Design = "http://schemas.microsoft.com/expression/blend/2008";
    public const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private readonly int[] _lineStarts;
    public string Text { get; }
    public IReadOnlyList<XamlHotReloadNode> Nodes { get; }
    public XamlHotReloadNode Root => Nodes[0];
    public long Work { get; }

    private XamlHotReloadTree(string text, IReadOnlyList<XamlHotReloadNode> nodes, int[] lineStarts, long work)
    {
        Text = text;
        Nodes = nodes;
        _lineStarts = lineStarts;
        Work = work;
    }

    /// <summary>Null with a status when the text does not parse: halfway through typing, that is the normal case.</summary>
    public static XamlHotReloadTree? TryParse(string? text, out string status)
    {
        status = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            status = "The file is empty.";
            return null;
        }
        if (text.Length > MaximumLength)
        {
            status = "The file is too large to compare live.";
            return null;
        }
        XamlPropertySourceDocument document;
        try
        {
            document = XamlPropertySourceDocument.Parse(text);
        }
        catch (Exception exception) when (exception is XmlException or ArgumentException or InvalidOperationException)
        {
            status = "Nothing to apply yet: the XAML does not parse.";
            return null;
        }
        long work = 0;
        var nodes = new List<XamlHotReloadNode>(document.Elements.Count);
        var bySource = new Dictionary<XamlPropertySourceDocument.Element, XamlHotReloadNode>(document.Elements.Count, ReferenceEqualityComparer.Instance);
        foreach (var element in document.Elements)
        {
            work++;
            var parent = element.Parent is null ? null : bySource[element.Parent];
            var node = new XamlHotReloadNode { Index = nodes.Count, Start = element.Start, Name = element.Xml.Name, Parent = parent };
            bySource[element] = node;
            nodes.Add(node);
            if (parent is not null)
            {
                node.SiblingIndex = parent.Children.Count;
                parent.Children.Add(node);
            }
            node.Text = DirectText(element.Xml);
            if (parent?.ContextRoot is { } inherited)
            {
                node.ContextRoot = inherited;
                node.ContextDescription = parent.ContextDescription;
            }
            else if (OwnContext(node) is { } context)
            {
                node.ContextRoot = node;
                node.ContextDescription = context;
            }
            if (node.IsPropertyElement)
            {
                // A property element is a value of its owner: text is a plain value, objects are compared as elements of their own.
                if (parent is { IsPropertyElement: false })
                    parent.Properties[PropertyName(node.LocalName, parent.LocalName)] = element.Xml.HasElements
                        ? new(XamlValueKind.Complex, "") : new(XamlValueKind.Literal, node.Text);
                continue;
            }
            foreach (var attribute in element.Attributes)
            {
                work++;
                var xml = attribute.Xml;
                if (xml.IsNamespaceDeclaration) continue;
                string ns = xml.Name.NamespaceName, local = xml.Name.LocalName;
                if (ns == Design) continue; // Design-time values never reach the running application.
                if (ns == Xaml)
                {
                    if (local == "Name") node.Identity = xml.Value;
                    else if (local == "Key") node.Key = xml.Value;
                    else if (local == "Class") node.ClassName = xml.Value;
                    node.Properties["x:" + local] = new(XamlValueKind.Directive, xml.Value);
                    continue;
                }
                if (ns == Compatibility)
                {
                    node.Properties["mc:" + local] = new(XamlValueKind.Directive, xml.Value);
                    continue;
                }
                if (ns.Length == 0 && local == "Name")
                {
                    node.Identity ??= xml.Value;
                    node.Properties["Name"] = new(XamlValueKind.Directive, xml.Value);
                    continue;
                }
                string name = PropertyName(local, node.LocalName);
                node.Properties[name] = Classify(element.Xml, name, xml.Value);
            }
        }
        if (nodes.Count == 0)
        {
            status = "The file has no root element.";
            return null;
        }
        return new(text, nodes, LineStarts(text), work);
    }

    /// <summary><c>Button.Background</c> on a Button is its own Background; <c>Grid.Row</c> stays attached, as the inspector names it.</summary>
    public static string PropertyName(string name, string ownerType)
    {
        int dot = name.IndexOf('.');
        return dot > 0 && string.Equals(name[..dot], ownerType, StringComparison.Ordinal) ? name[(dot + 1)..] : name;
    }

    private static XamlValue Classify(XElement element, string property, string value)
    {
        if (value.StartsWith("{}", StringComparison.Ordinal)) return new(XamlValueKind.Literal, value[2..]);
        if (value.StartsWith('{'))
        {
            var trimmed = value.Trim();
            if (IsXamlNull(element, trimmed)) return new(XamlValueKind.Null, "");
            return new(XamlValueKind.Markup, trimmed);
        }
        return IsEvent(property, value) ? new(XamlValueKind.Event, value) : new(XamlValueKind.Literal, value);
    }

    private static bool IsXamlNull(XElement element, string value)
    {
        if (!value.EndsWith('}')) return false;
        var inner = value[1..^1].Trim();
        int colon = inner.IndexOf(':');
        if (colon <= 0 || inner[(colon + 1)..] is not ("Null" or "NullExtension")) return false;
        return element.GetNamespaceOfPrefix(inner[..colon])?.NamespaceName == Xaml;
    }

    /// <summary>The extension's name, such as <c>StaticResource</c>, and its single positional argument when it has nothing else.</summary>
    public static (string Name, string? Key) MarkupParts(string value)
    {
        var inner = value.Trim().TrimStart('{').TrimEnd('}').Trim();
        int space = inner.IndexOfAny([' ', '\t', '\r', '\n']);
        string name = space < 0 ? inner : inner[..space];
        string rest = space < 0 ? "" : inner[(space + 1)..].Trim();
        bool simple = rest.Length > 0 && rest.IndexOfAny(['{', '}', ',', '=']) < 0;
        return (name, simple ? rest : null);
    }

    private static readonly HashSet<string> EventNames = new(StringComparer.Ordinal)
    {
        "Click", "Loaded", "Unloaded", "Initialized", "Checked", "Unchecked", "Indeterminate", "Opened", "Closed", "Closing", "Activated",
        "Deactivated", "Executed", "CanExecute", "Selected", "Unselected", "Expanded", "Collapsed", "Scroll", "Tick", "Completed",
        "ContentRendered", "SourceInitialized", "Drop", "GotFocus", "LostFocus", "ToolTipOpening", "ToolTipClosing", "ContextMenuOpening",
        "ContextMenuClosing", "RequestBringIntoView", "Navigated", "Navigating", "LoadCompleted", "SelectionChanged", "TextChanged",
    };

    private static readonly string[] EventSuffixes =
        ["Changed", "Click", "MouseDown", "MouseUp", "KeyDown", "KeyUp", "Enter", "Leave", "MouseMove", "Wheel", "Opening", "Closing", "Opened", "Closed", "Loaded", "Unloaded"];

    /// <summary>
    /// XAML does not say whether an attribute is a property or an event without the type, which the IDE does not load here. A handler is a
    /// method name on a well-known event name; a property that looks like one still reaches the running app, which says it has no such property.
    /// </summary>
    private static bool IsEvent(string property, string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_') || !value.All(c => char.IsLetterOrDigit(c) || c == '_')
            || value.Equals("True", StringComparison.OrdinalIgnoreCase) || value.Equals("False", StringComparison.OrdinalIgnoreCase)) return false;
        string name = property[(property.LastIndexOf('.') + 1)..];
        return EventNames.Contains(name) || name.StartsWith("Preview", StringComparison.Ordinal) && name.Length > 7
            || EventSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length);
    }

    private static string? OwnContext(XamlHotReloadNode node)
    {
        string name = node.LocalName;
        if (node.IsPropertyElement)
        {
            string property = name[(name.IndexOf('.') + 1)..];
            return property switch
            {
                "Resources" => "resources",
                "Triggers" => "triggers",
                "VisualStateGroups" => "visual states",
                _ when property.EndsWith("Template", StringComparison.Ordinal) || property.EndsWith("Style", StringComparison.Ordinal)
                    || property.EndsWith("TemplateSelector", StringComparison.Ordinal) || property == "ItemsPanel" => "a template or style",
                _ => null,
            };
        }
        if (name == "ResourceDictionary") return "resources";
        if (name == "Style" || name.EndsWith("Trigger", StringComparison.Ordinal) || name == "Setter" || name == "EventSetter") return "a style";
        if (name.EndsWith("Template", StringComparison.Ordinal)) return "a template";
        if (name == "Storyboard" || name.EndsWith("Animation", StringComparison.Ordinal) || name.EndsWith("AnimationUsingKeyFrames", StringComparison.Ordinal)) return "an animation";
        return name is "VisualStateGroup" or "VisualState" or "VisualTransition" ? "visual states" : null;
    }

    private static string DirectText(XElement element)
    {
        StringBuilder? text = null;
        foreach (var node in element.Nodes())
            if (node is XText part) (text ??= new()).Append(part.Value);
        return text is null ? "" : Collapse(text.ToString());
    }

    /// <summary>XAML's default whitespace handling: runs of white space become one space, and the ends are trimmed.</summary>
    public static string Collapse(string text)
    {
        var builder = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text)
        {
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                space = builder.Length > 0;
                continue;
            }
            if (space)
            {
                builder.Append(' ');
                space = false;
            }
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                starts.Add(i + 1);
            }
            else if (text[i] == '\n') starts.Add(i + 1);
        }
        return [.. starts];
    }

    /// <summary>One-based line and column of an offset, as <see cref="XamlPropertySourceDocument.Position"/> counts them.</summary>
    public (int Line, int Column) Position(int offset)
    {
        int index = Array.BinarySearch(_lineStarts, offset);
        if (index < 0) index = ~index - 1;
        return (index + 1, offset - _lineStarts[index] + 1);
    }

    /// <summary>The offset of a one-based line and column inside its line, or -1, as <see cref="XamlPropertySourceDocument.TryOffset"/> decides.</summary>
    public int Offset(int line, int column)
    {
        if (line < 1 || column < 1 || line > _lineStarts.Length) return -1;
        int start = _lineStarts[line - 1], end = start;
        while (end < Text.Length && Text[end] is not ('\r' or '\n')) end++;
        return column > end - start ? -1 : start + column - 1;
    }
}
