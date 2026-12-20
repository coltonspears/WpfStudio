using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Xaml;

/// <summary>What a XAML file's text alone says: what is named in it, and which piece of markup surrounds which. It loads no types, so the editor asks it directly.</summary>
public static class XamlOutline
{
    private const int MaximumEntries = 5000;

    /// <summary>The pieces of markup around a selection: the parts of a markup extension, the value, the attribute, the tag, what is between two tags, the element.</summary>
    public static IReadOnlyList<SourceRange> Around(string text, int start, int length, CancellationToken token = default)
    {
        int end = start + length;
        var ranges = new List<SourceRange>();
        void Add(int first, int last)
        {
            if (first <= start && last >= end && last - first > length) ranges.Add(new(first, last - first));
        }
        void AddTrimmed(int first, int last)
        {
            while (first < last && char.IsWhiteSpace(text[first])) first++;
            while (last > first && char.IsWhiteSpace(text[last - 1])) last--;
            Add(first, last);
        }

        int comment = start == 0 ? -1 : text.LastIndexOf("<!--", start - 1, StringComparison.Ordinal);
        if (comment >= 0 && text.IndexOf("-->", comment + 4, StringComparison.Ordinal) is >= 0 and var close && close + 3 >= end)
        {
            if (start >= comment + 4) AddTrimmed(comment + 4, close);
            Add(comment, close + 3);
        }
        foreach (var element in XamlSyntax.Read(text, token))
        {
            if (element.Start > start || element.End < end) continue;
            Add(element.NameStart, element.NameStart + element.NameLength);
            Add(element.Start, element.StartTagEnd);
            Add(element.Start, element.End);
            if (element.EndTagStart is { } endTag)
            {
                AddTrimmed(element.StartTagEnd, endTag);
                Add(endTag + 2, endTag + 2 + element.NameLength);
                Add(endTag, element.End);
            }
            foreach (var attribute in element.Attributes)
            {
                int quote = attribute.ValueEnd < text.Length && text[attribute.ValueEnd] is '"' or '\'' ? 1 : 0;
                if (attribute.NameStart > start || attribute.ValueEnd + quote < end) continue;
                Add(attribute.NameStart, attribute.NameStart + attribute.NameLength);
                Add(attribute.ValueStart, attribute.ValueEnd);
                Add(attribute.NameStart, attribute.ValueEnd + quote);
                if (attribute.ValueStart <= start && attribute.ValueEnd >= end) AddExtensionParts(text, attribute.ValueStart, attribute.ValueEnd, start, end, AddTrimmed, Add);
            }
        }
        return ranges.Distinct().OrderBy(range => range.Length).ToArray();
    }

    /// <summary>In <c>{Binding Name, Converter={StaticResource Upper}}</c>: each argument, what is between the braces, and the extension with them.</summary>
    private static void AddExtensionParts(string text, int first, int last, int start, int end, Action<int, int> addTrimmed, Action<int, int> add)
    {
        int open = start - 1, depth = 0;
        while (true)
        {
            for (; open >= first; open--)
                if (text[open] == '}') depth++;
                else if (text[open] == '{' && depth-- == 0) break;
            if (open < first) return;
            // The argument the selection is in runs between the commas of this extension, not those of one inside it.
            int argument = open + 1, close = -1;
            depth = 0;
            for (int i = open + 1; i < last; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && depth-- == 0)
                {
                    close = i;
                    break;
                }
                else if (text[i] == ',' && depth == 0)
                {
                    addTrimmed(argument, i);
                    argument = i + 1;
                }
            }
            if (close < 0) return;
            addTrimmed(argument, close);
            addTrimmed(open + 1, close);
            add(open, close + 1);
            open--;
            depth = 0;
        }
    }

    /// <summary>The root, the named elements, and the resources with their keys, in the order they are written.</summary>
    public static IReadOnlyList<OutlineEntry> Declarations(string text, CancellationToken token = default)
    {
        var entries = new List<OutlineEntry>();
        var names = new Dictionary<XamlSyntax.Element, string>();
        var lineStarts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineStarts.Add(i + 1);
        foreach (var element in XamlSyntax.Read(text, token))
        {
            if (entries.Count >= MaximumEntries) break;
            if (Describe(element) is not var (name, at)) continue;
            names[element] = name;
            string? container = null;
            for (var parent = element.Parent; parent is not null && container is null; parent = parent.Parent) container = names.GetValueOrDefault(parent);
            int line = lineStarts.BinarySearch(at) is >= 0 and var exact ? exact : ~lineStarts.BinarySearch(at) - 1;
            entries.Add(new(name, element.LocalName, null, container, element.Start, element.End, line + 1, at - lineStarts[line] + 1));
        }
        return entries;
    }

    private static (string Name, int At)? Describe(XamlSyntax.Element element)
    {
        if (element.Attribute(XamlSyntax.Language, "Name") is { Value.Text.Length: > 0 } name) return (name.Value.Text, name.ValueStart);
        if (element.Attribute("Name") is { Value.Text.Length: > 0 } plain) return (plain.Value.Text, plain.ValueStart);
        if (element.Attribute(XamlSyntax.Language, "Key") is { Value.Text.Length: > 0 } key) return (key.Value.Text, key.ValueStart);
        if (element.Parent is null)
            return element.Attribute(XamlSyntax.Language, "Class") is { Value.Text.Length: > 0 } type ? (type.Value.Text[(type.Value.Text.LastIndexOf('.') + 1)..], type.ValueStart) : (element.LocalName, element.NameStart);
        // A style or template without a key applies to a type, which is how it is known.
        return element.LocalName switch
        {
            "Style" when element.Parent.LocalName is var parent && (parent == "ResourceDictionary" || parent.EndsWith(".Resources", StringComparison.Ordinal)) => ForType(element, "TargetType"),
            "DataTemplate" or "HierarchicalDataTemplate" => ForType(element, "DataType"),
            _ => null
        };
    }

    private static (string, int)? ForType(XamlSyntax.Element element, string attribute)
    {
        if (element.Attribute(attribute) is not { Value.Text.Length: > 0 } type) return null;
        var name = XamlSyntax.ParseExtension(type.Value.Text) is { } extension ? (extension.Argument("TypeName") ?? extension.Positional)?.Value ?? type.Value.Text : type.Value.Text;
        return (name, type.ValueStart);
    }
}
