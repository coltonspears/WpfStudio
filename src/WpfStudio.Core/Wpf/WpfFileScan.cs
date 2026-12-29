using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Wpf;

/// <summary>
/// What one C# or XAML file says by itself, whatever the rest of the workspace holds. It stays good for as long as the file has
/// this text, so the index reads and parses again only the files that changed.
/// </summary>
/// <param name="Stamp">The file as it was when this text was read from the disk; null for the text of an open document, or where the disk gives no stamp to trust.</param>
internal sealed partial record WpfFileScan(string Path, string Text, FileChangeStamp? Stamp, IReadOnlyList<string> Namespaces, IReadOnlyList<WpfItem> Items, WpfMarkup? Markup, WorkspaceDiagnostic? Broken)
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [GeneratedRegex(@"\bnamespace\s+([\w.]+)")]
    private static partial Regex NamespacePattern();

    [GeneratedRegex(@"\{(StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?([^{}\s,]+)\s*\}")]
    private static partial Regex ResourcePattern();

    [GeneratedRegex(@"\b(?:partial\s+)?class\s+(\w+)(?:\s*:\s*([^\r\n{]+))?")]
    private static partial Regex ClassPattern();

    public static IReadOnlyList<string> NamespacesIn(string text) => [.. NamespacePattern().Matches(text).Select(match => match.Groups[1].Value)];

    public static WpfFileScan Of(string path, string text, FileChangeStamp? stamp) =>
        path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? new(path, text, stamp, NamespacesIn(text), Classes(path, text), null, null) : OfMarkup(path, text, stamp);

    private static WpfItem[] Classes(string path, string text)
    {
        var items = new List<WpfItem>();
        foreach (Match match in ClassPattern().Matches(text))
        {
            var name = match.Groups[1].Value;
            var kind = name.EndsWith("ViewModel", StringComparison.Ordinal) ? "ViewModel" : match.Groups[2].Value.Contains("ValueConverter", StringComparison.Ordinal) ? "Converter" : null;
            if (kind is not null) items.Add(new(kind, name, path, WpfIndexService.LineAt(text, match.Index)));
        }
        return [.. items];
    }

    private static WpfFileScan OfMarkup(string path, string text, FileChangeStamp? stamp)
    {
        XDocument xml;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            xml = XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        }
        catch (XmlException exception)
        {
            return new(path, text, stamp, NamespacesIn(text), [], null, new("XAML001", exception.Message, "Warning", path, exception.LineNumber, exception.LinePosition, 0, 0));
        }
        var root = xml.Root!;
        var lineStarts = LineStarts(text);
        List<WpfItem> items = [new(root.Name.LocalName, root.Attribute(Xaml + "Class")?.Value ?? System.IO.Path.GetFileName(path), path, 1)];
        var scopes = new ScopeReader(path, text, lineStarts);
        var references = new List<ResourceReference>();
        var reachable = new Dictionary<XElement, ScopeChain?>();
        var sources = new List<string>();
        foreach (var element in root.DescendantsAndSelf())
        {
            var key = element.Attribute(Xaml + "Key");
            if (key is not null && !key.Value.StartsWith('{'))
            {
                scopes.Declare(element, key);
                items.Add(new(element.Name.LocalName, key.Value, path, Line(key), key.Value));
            }
            else if (element.Name.LocalName is "Style" or "DataTemplate" or "ControlTemplate")
            {
                items.Add(new(element.Name.LocalName, element.Attribute("TargetType")?.Value ?? element.Attribute("DataType")?.Value ?? "Implicit template", path, Line(element)));
            }
            if (element.Name.LocalName == "ResourceDictionary" && element.Attribute("Source") is { } source) sources.Add(source.Value);
        }
        foreach (var element in root.DescendantsAndSelf())
        {
            // A lookup starts at the element's own resources and goes outwards.
            var chain = element.Parent is { } parent ? reachable[parent] : null;
            if (element.Elements().FirstOrDefault(child => child.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) is { } resources) chain = new(scopes.Of(resources), chain);
            if (element.Name.LocalName == "ResourceDictionary") chain = new(scopes.Of(element), chain);
            reachable[element] = chain;
            foreach (var attribute in element.Attributes())
            {
                if (!attribute.Value.StartsWith('{') || attribute.Value.StartsWith("{}", StringComparison.Ordinal)) continue;
                var span = AttributeValueSpan(text, lineStarts, attribute);
                // XML attributes expose decoded values; edits must use offsets in the original escaped source.
                foreach (Match match in ResourcePattern().Matches(text.Substring(span.Start, span.Length)))
                {
                    var name = match.Groups[2];
                    references.Add(new(System.Net.WebUtility.HtmlDecode(name.Value), Line(attribute), span.Start + name.Index, name.Length, match.Groups[1].Value == "DynamicResource", chain));
                }
            }
        }
        var application = root.Name.LocalName == "Application" ? root.Elements().FirstOrDefault(child => child.Name.LocalName == "Application.Resources") : null;
        return new(path, text, stamp, NamespacesIn(text), items, new(scopes.Declarations, references, sources, scopes.Of(root), root.Name.LocalName == "Application", application is null ? null : scopes.Of(application)), null);
    }

    private static int Line(XObject node) => ((IXmlLineInfo)node).LineNumber;

    /// <summary>The offset each line starts at, found once per file: every keyed resource and markup extension asks for its line's.</summary>
    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        // XmlReader ends a line at \r\n, \n or a bare \r.
        for (var offset = 0; ;)
        {
            var next = text.AsSpan(offset).IndexOfAny('\r', '\n');
            if (next < 0) break;
            offset += next + 1;
            if (text[offset - 1] == '\r' && offset < text.Length && text[offset] == '\n') offset++;
            starts.Add(offset);
        }
        return [.. starts];
    }

    private static (int Start, int Length) AttributeValueSpan(string text, int[] lineStarts, XAttribute attribute)
    {
        var info = (IXmlLineInfo)attribute;
        var offset = lineStarts[Math.Clamp(info.LineNumber, 1, lineStarts.Length) - 1];
        offset += info.LinePosition - 1;
        var equal = text.IndexOf('=', offset);
        var quote = equal + 1;
        while (quote < text.Length && char.IsWhiteSpace(text[quote])) quote++;
        var end = quote < text.Length ? text.IndexOf(text[quote], quote + 1) : -1;
        return (quote + 1, Math.Max(0, end - quote - 1));
    }

    /// <summary>Turns the elements that hold resources into <see cref="ResourceScope"/>s, so that the parsed document need not be kept.</summary>
    private sealed class ScopeReader(string path, string text, int[] lineStarts)
    {
        // The keys each element declares directly, the last declaration of a key winning.
        private readonly Dictionary<XElement, Dictionary<string, ResourceDeclaration>> _keys = [];
        private readonly Dictionary<XElement, ResourceScope> _scopes = [];

        public List<ResourceDeclaration> Declarations { get; } = [];

        public void Declare(XElement element, XAttribute key)
        {
            var span = AttributeValueSpan(text, lineStarts, key);
            var scope = element.Parent is { } parent ? $"{Line(parent)}:{((IXmlLineInfo)parent).LinePosition}" : "root";
            var declaration = new ResourceDeclaration(key.Value, path, Line(key), span.Start, span.Length, scope);
            Declarations.Add(declaration);
            if (element.Parent is null) return;
            if (!_keys.TryGetValue(element.Parent, out var keys)) _keys[element.Parent] = keys = new(StringComparer.Ordinal);
            keys[key.Value] = declaration;
        }

        /// <summary>Every key of the file must have been declared before.</summary>
        public ResourceScope Of(XElement container)
        {
            if (_scopes.TryGetValue(container, out var known)) return known;
            var nested = container.Elements().Where(child => child.Name.LocalName == "ResourceDictionary");
            var merged = container.Elements().Where(child => child.Name.LocalName == "ResourceDictionary.MergedDictionaries").SelectMany(child => child.Elements());
            // The last of each wins, and a nested dictionary comes before a merged one.
            return _scopes[container] = new(path, _keys.GetValueOrDefault(container), [.. nested.Reverse().Concat(merged.Reverse()).Select(Of)], container.Attribute("Source")?.Value);
        }
    }
}

/// <param name="Sources">The Source of every ResourceDictionary, as written.</param>
/// <param name="ApplicationResources">The resources every page of the project can use, when this declares its Application.</param>
internal sealed record WpfMarkup(IReadOnlyList<ResourceDeclaration> Declarations, IReadOnlyList<ResourceReference> References, IReadOnlyList<string> Sources, ResourceScope Root, bool IsApplication, ResourceScope? ApplicationResources);

/// <summary>A use of a key through StaticResource or DynamicResource, with the resources it is looked up in.</summary>
internal sealed record ResourceReference(string Key, int Line, int Start, int Length, bool IsDynamic, ScopeChain? Scopes);

/// <summary>The resources nearest to an element, then those further out.</summary>
internal sealed record ScopeChain(ResourceScope Nearest, ScopeChain? Outer);

/// <summary>An element that holds resources.</summary>
/// <param name="path">The file it is in.</param>
/// <param name="keys">Those declared directly in it, or null for none.</param>
/// <param name="within">The dictionaries in it, in the order they are searched.</param>
/// <param name="source">The file it takes its resources from, as written.</param>
internal sealed class ResourceScope(string path, Dictionary<string, ResourceDeclaration>? keys, IReadOnlyList<ResourceScope> within, string? source)
{
    public string Path { get; } = path;
    public Dictionary<string, ResourceDeclaration>? Keys { get; } = keys;
    public IReadOnlyList<ResourceScope> Within { get; } = within;
    public string? Source { get; } = source;
}
