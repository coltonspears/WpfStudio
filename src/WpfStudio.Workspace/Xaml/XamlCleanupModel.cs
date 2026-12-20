using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>A project as XAML cleanup sees it. <paramref name="References"/> are the paths of the projects it references.</summary>
internal sealed record XamlCleanupProject(string Path, string Name, string Assembly, bool IsExecutable, IReadOnlyList<string> References);

/// <summary>
/// A XAML file of the solution. <paramref name="Text"/> is null when it could not be read; <paramref name="ResourcePath"/> is the
/// evaluated logical path pack URIs name it by, null when the project does not compile it as a resource.
/// </summary>
internal sealed record XamlCleanupFile(string Path, string? Text, IReadOnlyList<string> Projects, string? ResourcePath, string Kind, string? Status = null);

/// <summary>Everything one cleanup analysis looks at. <paramref name="Limits"/> name inputs that could not be seen.</summary>
internal sealed record XamlCleanupInput(IReadOnlyList<XamlCleanupProject> Projects, IReadOnlyList<XamlCleanupFile> Files,
    XamlCleanupSources CSharp, IReadOnlyList<string> Limits, string? ScopeProject = null, int MaximumFindings = 5000);

/// <summary>A parsed XAML file with the resource dictionaries it declares.</summary>
internal sealed class XamlCleanupDocument(XamlCleanupFile source, string text, IReadOnlyList<Element> elements, bool wellFormed, string hash)
{
    public XamlCleanupFile Source { get; } = source;
    public string Path => Source.Path;
    public string Text { get; } = text;
    public IReadOnlyList<Element> Elements { get; } = elements;
    public Element? Root { get; } = elements.FirstOrDefault(element => element.Parent is null);
    public bool WellFormed { get; } = wellFormed;
    public string Hash { get; } = hash;
    public Dictionary<Element, XamlCleanupDictionary> Dictionaries { get; } = [];
    public XamlCleanupDictionary? RootDictionary { get; set; }
    public XamlCleanupDictionary? ApplicationDictionary { get; set; }
    public bool IsApplication => Source.Kind == "ApplicationDefinition" || Root?.LocalName == "Application";
    public bool IsDictionaryFile => Root is { } root && root.LocalName == "ResourceDictionary";

    /// <summary>Themes/Generic.xaml and the per-theme dictionaries WPF loads by convention, not by a Source.</summary>
    public bool IsTheme
    {
        get
        {
            var normalized = Path.Replace('\\', '/');
            if (!normalized.Contains("/Themes/", StringComparison.OrdinalIgnoreCase)) return false;
            var name = System.IO.Path.GetFileNameWithoutExtension(Path);
            return name.Equals("Generic", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Aero", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Luna", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Royale", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Classic", StringComparison.OrdinalIgnoreCase);
        }
    }

    private int[]? _lines;

    public (int Line, int Column) Position(int offset)
    {
        _lines ??= LineStarts(Text);
        int index = Array.BinarySearch(_lines, offset);
        if (index < 0) index = ~index - 1;
        return (index + 1, offset - _lines[Math.Max(0, index)] + 1);
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n' || text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')) starts.Add(i + 1);
        return [.. starts];
    }
}

/// <summary>
/// One resource dictionary: a <c>ResourceDictionary</c> element, or the entries of a <c>X.Resources</c> property written without
/// one. Entries are the keyed resources it declares itself; merged dictionaries are searched after them, last first, as WPF does.
/// </summary>
internal sealed class XamlCleanupDictionary(XamlCleanupDocument document, Element element, Element owner)
{
    public XamlCleanupDocument Document { get; } = document;
    /// <summary>The ResourceDictionary element, or the property element whose children are the entries.</summary>
    public Element Element { get; } = element;
    /// <summary>The element whose resources these are; the dictionary itself for a file root or a merged dictionary.</summary>
    public Element Owner { get; } = owner;
    public List<XamlCleanupDeclaration> Entries { get; } = [];
    public Dictionary<string, List<XamlCleanupDeclaration>> ByKey { get; } = new(StringComparer.Ordinal);
    public List<XamlCleanupDictionary> Merged { get; } = [];
    public string? Source { get; set; }
    public XamlCleanupDocument? SourceDocument { get; set; }
    /// <summary>The merged dictionary, when this one is a Source reference.</summary>
    public XamlCleanupDictionary? SourceTarget => SourceDocument?.RootDictionary;
    /// <summary>True when a key this analysis cannot read could match any lookup: a custom or code-backed dictionary, a key
    /// computed by x:Static, a merged dictionary that is not a plain ResourceDictionary, or a Source that names nothing known.</summary>
    public bool Uncertain { get; set; }
    /// <summary>True for a dictionary merged into another one; lookups reach it only through that one.</summary>
    public bool IsMergedChild { get; set; }

    public string Describe()
    {
        var file = System.IO.Path.GetFileName(Document.Path);
        if (ReferenceEquals(Owner, Document.Root) && Document.IsApplication) return "the application resources in " + file;
        if (ReferenceEquals(Element, Document.Root)) return file;
        return $"the {Owner.LocalName} resources in {file}";
    }
}

/// <summary>A keyed resource: the element and its literal key.</summary>
internal sealed class XamlCleanupDeclaration(XamlCleanupDictionary dictionary, Element element, string key)
{
    public XamlCleanupDictionary Dictionary { get; } = dictionary;
    public XamlCleanupDocument Document => Dictionary.Document;
    public Element Element { get; } = element;
    public string Key { get; } = key;
}

/// <summary>A StaticResource or DynamicResource use with a key written as text.</summary>
internal sealed record XamlCleanupReference(XamlCleanupDocument Document, Element Element, int Position, int Length, string Key, bool IsDynamic, bool IsDeferred);
