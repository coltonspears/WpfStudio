using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Finds XAML nobody uses, and StaticResource uses that fail at run time, across a whole solution. It reads markup only and runs
/// nothing. Its rule is that a false "unused" is the worst thing it can say: whatever it cannot follow (a DynamicResource, a key
/// in C#, a lookup from a dictionary that is merged elsewhere, an unknown merged dictionary) marks every declaration of that key
/// as used, and whatever it could not read lowers every finding to Likely.
/// </summary>
internal sealed partial class XamlCleanupAnalyzer
{
    private const string Certain = "Certain", Likely = "Likely";
    private readonly XamlCleanupInput _input;
    private readonly CancellationToken _token;
    private readonly List<XamlCleanupDocument> _documents = [];
    private readonly Dictionary<string, XamlCleanupDocument> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XamlCleanupProject> _projects = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<XamlCleanupReference> _references = [];
    /// <summary>Keys some use could reach anywhere: every declaration with one of these keys is used.</summary>
    private readonly HashSet<string> _usedEverywhere = new(StringComparer.Ordinal);
    /// <summary>Declarations a StaticResource use was resolved to.</summary>
    private readonly HashSet<XamlCleanupDeclaration> _used = [];
    /// <summary>Every literal x:Key anywhere in the solution's XAML, also in dictionaries that are not resource scopes.</summary>
    private readonly Dictionary<string, int> _keyCounts = new(StringComparer.Ordinal);
    /// <summary>Words in XAML attribute values other than names themselves: what an ElementName, TargetName or x:Reference could name.</summary>
    private readonly HashSet<string> _nameWords = new(StringComparer.Ordinal);
    /// <summary>Words in XAML values, compared without case, by the number of files that hold them: where a dictionary file is named.</summary>
    private readonly Dictionary<string, int> _fileWords = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<XamlCleanupDocument> _sourceTargets = [];
    private readonly List<XamlCleanupFinding> _findings = [];
    private bool _unresolvedSourceAnywhere;
    private string? _incomplete;

    private XamlCleanupAnalyzer(XamlCleanupInput input, CancellationToken token)
    {
        _input = input;
        _token = token;
    }

    public static (IReadOnlyList<XamlCleanupFinding> Findings, bool Truncated) Analyze(XamlCleanupInput input, CancellationToken token)
    {
        var analyzer = new XamlCleanupAnalyzer(input, token);
        return analyzer.Run();
    }

    private (IReadOnlyList<XamlCleanupFinding>, bool) Run()
    {
        foreach (var project in _input.Projects) _projects.TryAdd(project.Path, project);
        Parse();
        foreach (var document in _documents) BuildDictionaries(document);
        LinkSources();
        CollectReferences();
        var unread = _input.Files.Count(file => file.Text is null);
        var limits = _input.Limits.ToList();
        if (unread > 0) limits.Insert(0, unread == 1 ? "1 XAML file could not be read" : $"{unread} XAML files could not be read");
        int broken = _documents.Count(document => !document.WellFormed);
        if (broken > 0) limits.Add(broken == 1 ? "1 XAML file is not well-formed XML" : $"{broken} XAML files are not well-formed XML");
        _incomplete = limits.Count == 0 ? null : string.Join("; ", limits);
        ResolveReferences();
        ReportUnmergedDictionaries();
        ReportUnusedResources();
        ReportDuplicates();
        ReportUnusedNames();
        ReportUnusedNamespaces();
        var order = XamlCleanupKinds.All.Select((kind, index) => (kind, index)).ToDictionary(item => item.kind, item => item.index);
        var scoped = _findings.Where(finding => _input.ScopeProject is null || InScope(finding.Path))
            .OrderBy(finding => order.GetValueOrDefault(finding.Kind, 99)).ThenBy(finding => finding.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(finding => finding.Start).ToList();
        int maximum = Math.Clamp(_input.MaximumFindings, 1, 20_000);
        return (scoped.Take(maximum).ToArray(), scoped.Count > maximum);
    }

    private bool InScope(string path) => _byPath.TryGetValue(path, out var document)
        && document.Source.Projects.Contains(_input.ScopeProject!, StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Reading

    private void Parse()
    {
        var files = _input.Files.Where(file => file.Text is not null).ToArray();
        var parsed = new XamlCleanupDocument[files.Length];
        Parallel.For(0, files.Length, new ParallelOptions { CancellationToken = _token }, i =>
        {
            var file = files[i];
            var text = file.Text!;
            parsed[i] = new(file, text, Read(text, _token), XamlInspections.IsWellFormed(text, _token),
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        });
        foreach (var document in parsed)
        {
            if (!_byPath.TryAdd(document.Path, document)) continue;
            _documents.Add(document);
        }
    }

    private void BuildDictionaries(XamlCleanupDocument document)
    {
        _token.ThrowIfCancellationRequested();
        foreach (var element in document.Elements)
        {
            if (IsResourcesProperty(element) && element.Parent is { } owner)
            {
                if (XamlSchemaService.IgnoredElement(element)) continue;
                var content = element.Children.Where(child => !XamlSchemaService.IgnoredElement(child)).ToArray();
                // <X.Resources><ResourceDictionary>…</ResourceDictionary></X.Resources> is one dictionary, not one holding another.
                var wrapper = content.Length == 1 && IsDictionaryElement(content[0]) && content[0].Attribute(Language, "Key") is null ? content[0] : null;
                var dictionary = Create(document, wrapper ?? element, owner);
                document.Dictionaries[element] = dictionary;
                if (owner == document.Root && document.IsApplication && owner.LocalName == "Application") document.ApplicationDictionary = dictionary;
            }
            else if (IsDictionaryElement(element))
            {
                if (element == document.Root)
                {
                    document.RootDictionary = Create(document, element, element);
                    continue;
                }
                if (element.Parent is { } parent && IsMergedProperty(parent) && !XamlSchemaService.IgnoredElement(element))
                    Create(document, element, element).IsMergedChild = true;
            }
        }
        // Merged dictionaries are linked once all of the file's dictionaries exist.
        foreach (var dictionary in document.Dictionaries.Values.Distinct().ToArray())
            foreach (var property in dictionary.Element.Children.Where(IsMergedProperty))
                foreach (var child in property.Children.Where(child => !XamlSchemaService.IgnoredElement(child)))
                {
                    if (document.Dictionaries.TryGetValue(child, out var merged) && IsDictionaryElement(child)) dictionary.Merged.Add(merged);
                    else dictionary.Uncertain = true;
                }
    }

    private XamlCleanupDictionary Create(XamlCleanupDocument document, Element element, Element owner)
    {
        var dictionary = new XamlCleanupDictionary(document, element, owner);
        document.Dictionaries[element] = dictionary;
        if (IsDictionaryElement(element))
        {
            // A subclass declared in XAML, or one with code-behind, can hold keys only its code adds.
            if (element.Namespace is { } ns && ns != Presentation || element.Attribute(Language, "Class") is not null) dictionary.Uncertain = true;
            if (element.Attribute("Source") is { } source) dictionary.Source = source.Value.Text;
        }
        foreach (var child in element.Children)
        {
            if (child.LocalName.Contains('.') || XamlSchemaService.IgnoredElement(child)) continue;
            if (child.Attribute(Language, "Key") is not { } key) continue;
            if (!XamlResourceGraph.LiteralKey(key.Value.Text, out var literal))
            {
                // {x:Type} and {ComponentResourceKey} make keys no string can equal; {x:Static} can make a string.
                if (ParseExtension(key.Value.Text) is not { } extension || !(IsExtension(child, extension, Language, "Type")
                    || SplitName(extension.Name).Local is "ComponentResourceKey" or "ComponentResourceKeyExtension"))
                    dictionary.Uncertain = true;
                continue;
            }
            var declaration = new XamlCleanupDeclaration(dictionary, child, literal);
            dictionary.Entries.Add(declaration);
            (dictionary.ByKey.TryGetValue(literal, out var same) ? same : dictionary.ByKey[literal] = []).Add(declaration);
        }
        return dictionary;
    }

    /// <summary>Points each Source at the file it names, through the same evaluated URI rules the editor's resource lookup uses.</summary>
    private void LinkSources()
    {
        var identities = new List<XamlResourceDocument>();
        foreach (var file in _input.Files.Where(file => file.ResourcePath is { Length: > 0 }))
            foreach (var owner in file.Projects)
                if (_projects.TryGetValue(owner, out var project))
                    identities.Add(new(file.Path, null, project.Assembly, file.ResourcePath!, file.Kind == "ApplicationDefinition" ? "ApplicationDefinition" : file.Kind));
        var index = new XamlResourceIndex(identities, token: _token);
        foreach (var document in _documents)
            foreach (var dictionary in document.Dictionaries.Values.Distinct().Where(dictionary => dictionary.Source is not null))
            {
                _token.ThrowIfCancellationRequested();
                foreach (var owner in document.Source.Projects)
                {
                    if (!_projects.TryGetValue(owner, out var project) || document.Source.ResourcePath is not { Length: > 0 } logical) continue;
                    var origin = new XamlResourceDocument(document.Path, null, project.Assembly, logical,
                        document.Source.Kind == "ApplicationDefinition" ? "ApplicationDefinition" : document.Source.Kind);
                    if (index.ResolveSource(origin, dictionary.Source!, project.Assembly, _token).Document is { } target
                        && _byPath.TryGetValue(target.Path, out var resolved) && resolved.RootDictionary is not null)
                    {
                        dictionary.SourceDocument = resolved;
                        break;
                    }
                }
                if (dictionary.SourceDocument is null)
                {
                    dictionary.Uncertain = true;
                    _unresolvedSourceAnywhere = true;
                }
                else _sourceTargets.Add(dictionary.SourceDocument);
            }
    }

    // ------------------------------------------------------------------ Uses

    private void CollectReferences()
    {
        var perFile = new ConcurrentBag<(List<XamlCleanupReference> References, HashSet<string> Everywhere, HashSet<string> Names, HashSet<string> Files, Dictionary<string, int> Keys)>();
        Parallel.ForEach(_documents, new ParallelOptions { CancellationToken = _token }, document =>
        {
            var references = new List<XamlCleanupReference>();
            var everywhere = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keys = new Dictionary<string, int>(StringComparer.Ordinal);
            if (!document.WellFormed)
            {
                // Markup that does not parse cleanly could refer to anything in it.
                foreach (var word in Words(document.Text))
                {
                    everywhere.Add(word);
                    names.Add(word);
                    files.Add(word);
                }
            }
            foreach (var element in document.Elements)
            {
                bool elementForm = SplitName(element.LocalName).Local is "StaticResource" or "StaticResourceExtension" or "DynamicResource" or "DynamicResourceExtension"
                    && element.Namespace == Presentation;
                foreach (var attribute in element.Attributes)
                {
                    var value = attribute.Value.Text;
                    if (attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)) continue;
                    foreach (var word in FileWords(value)) files.Add(word);
                    bool isName = IsNameAttribute(attribute);
                    if (!isName) foreach (var word in Words(value)) names.Add(word);
                    if (IsKeyAttribute(attribute))
                    {
                        if (XamlResourceGraph.LiteralKey(value, out var key)) keys[key] = keys.GetValueOrDefault(key) + 1;
                        if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal)) Extension(document, element, attribute.NameStart, value, references, everywhere);
                        continue;
                    }
                    if (attribute.Name == "ResourceKey")
                    {
                        if (elementForm && XamlResourceGraph.LiteralKey(value, out var key))
                            references.Add(new(document, element, element.Start, element.End - element.Start, key,
                                element.LocalName.StartsWith("Dynamic", StringComparison.Ordinal), IsDeferred(element)));
                        else if (XamlResourceGraph.LiteralKey(value, out var other)) everywhere.Add(other);
                        else Extension(document, element, attribute.NameStart, value, references, everywhere);
                        continue;
                    }
                    if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal))
                        Extension(document, element, attribute.NameStart, value, references, everywhere);
                }
            }
            perFile.Add((references, everywhere, names, files, keys));
        });
        foreach (var (references, everywhere, names, files, keys) in perFile)
        {
            _references.AddRange(references);
            _usedEverywhere.UnionWith(everywhere);
            _nameWords.UnionWith(names);
            foreach (var word in files) _fileWords[word] = _fileWords.GetValueOrDefault(word) + 1;
            foreach (var (key, count) in keys) _keyCounts[key] = _keyCounts.GetValueOrDefault(key) + count;
        }
    }

    /// <summary>
    /// Reads one markup extension and those nested in its arguments. StaticResource and DynamicResource with a key written as text
    /// become uses; every other extension's arguments are taken as possible keys, because an extension this analysis does not
    /// know (a localisation or theme extension, say) may well look a resource up by one.
    /// </summary>
    private void Extension(XamlCleanupDocument document, Element element, int position, string value, List<XamlCleanupReference> references, HashSet<string> everywhere, int depth = 0)
    {
        if (depth > 16 || ParseExtension(value) is not { } extension) return;
        var local = SplitName(extension.Name).Local;
        bool isStatic = local is "StaticResource" or "StaticResourceExtension", isDynamic = local is "DynamicResource" or "DynamicResourceExtension";
        foreach (var argument in extension.Arguments)
        {
            var text = Unquote(argument.Value);
            if (text.StartsWith('{') && !text.StartsWith("{}", StringComparison.Ordinal))
            {
                Extension(document, element, position, text, references, everywhere, depth + 1);
                continue;
            }
            if ((isStatic || isDynamic) && (argument.Name is null || argument.Name == "ResourceKey"))
            {
                if (XamlResourceGraph.LiteralKey(text, out var key))
                    references.Add(new(document, element, position, Math.Max(1, element.StartTagEnd - position), key, isDynamic, IsDeferred(element)));
                continue;
            }
            if (XamlResourceGraph.LiteralKey(text, out var word)) everywhere.Add(word);
        }
    }

    /// <summary>Content WPF loads later than the markup around it: a resource's value or a template.</summary>
    private static bool IsDeferred(Element element)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            if (current.LocalName is "ControlTemplate" or "DataTemplate" or "HierarchicalDataTemplate" or "ItemsPanelTemplate" or "ItemContainerTemplate") return true;
            if (current.Parent is { } parent && (IsResourcesProperty(parent) || IsDictionaryElement(parent)) && current.Attribute(Language, "Key") is not null) return true;
            if (current.Parent is { } owner && (IsResourcesProperty(owner) || IsDictionaryElement(owner)) && current.LocalName is "Style") return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ Resolution

    private sealed class Search
    {
        public XamlCleanupDeclaration? Found;
        public readonly List<XamlCleanupDeclaration> Forward = [];
        public bool Uncertain;
        public readonly HashSet<XamlCleanupDictionary> Visited = [];
    }

    /// <summary>
    /// Looks <paramref name="key"/> up as WPF does in one dictionary: its own entries, then its merged dictionaries from the last.
    /// In the file of the use, an entry or merged dictionary that starts after the use is not there yet: it is a forward reference.
    /// </summary>
    private static bool Find(XamlCleanupDictionary dictionary, string key, XamlCleanupDocument? file, int position, Search search, bool forward = false)
    {
        if (!search.Visited.Add(dictionary)) return false;
        search.Uncertain |= dictionary.Uncertain;
        if (dictionary.Source is not null)
            return dictionary.SourceTarget is { } target && Find(target, key, file, position, search, forward);
        if (dictionary.ByKey.TryGetValue(key, out var declarations))
            foreach (var declaration in declarations)
            {
                bool sameFile = ReferenceEquals(declaration.Document, file);
                // A resource cannot use itself: <Style x:Key="A" BasedOn="{StaticResource A}"> finds an outer A.
                if (sameFile && declaration.Element.Start <= position && position < declaration.Element.End) continue;
                if (forward || sameFile && declaration.Element.Start > position)
                {
                    search.Forward.Add(declaration);
                    continue;
                }
                search.Found = declaration;
                return true;
            }
        for (int i = dictionary.Merged.Count - 1; i >= 0; i--)
        {
            var merged = dictionary.Merged[i];
            bool later = forward || ReferenceEquals(merged.Document, file) && merged.Element.Start > position;
            if (Find(merged, key, file, position, search, later)) return true;
        }
        return false;
    }

    /// <summary>The use's own file: each enclosing element's resources, nearest first.</summary>
    private static Search FindInFile(XamlCleanupReference reference)
    {
        var search = new Search();
        for (var current = reference.Element; current is not null; current = current.Parent)
        {
            if (reference.Document.Dictionaries.TryGetValue(current, out var own) && Find(own, reference.Key, reference.Document, reference.Position, search)) return search;
            foreach (var child in current.Children)
                if (IsResourcesProperty(child) && reference.Document.Dictionaries.TryGetValue(child, out var local)
                    && Find(local, reference.Key, reference.Document, reference.Position, search)) return search;
            // A derived style also sees the resources of the style it is based on; that chain is not followed here.
            if (current.LocalName == "Style" && current.Attribute("BasedOn") is not null) search.Uncertain = true;
        }
        return search;
    }

    /// <summary>The application resources a file's StaticResource uses fall back to: its project's, or those of every application that references it.</summary>
    private (List<XamlCleanupDictionary> Applications, bool Unknown) ApplicationsFor(XamlCleanupDocument document)
    {
        var result = new List<XamlCleanupDictionary>();
        bool unknown = false;
        foreach (var owner in document.Source.Projects)
        {
            _applications ??= _documents.Where(candidate => candidate.IsApplication).ToArray();
            var hosts = _applications.Where(candidate => candidate.Source.Projects.Any(project => project.Equals(owner, StringComparison.OrdinalIgnoreCase)
                || DependsOn(project, owner))).ToArray();
            if (hosts.Length == 0) unknown = true;
            foreach (var host in hosts)
                if (host.ApplicationDictionary is { } dictionary) result.Add(dictionary);
        }
        return (result, unknown);
    }

    private XamlCleanupDocument[]? _applications;
    private readonly Dictionary<(string, string), bool> _dependencies = [];

    private bool DependsOn(string project, string dependency)
    {
        if (_dependencies.TryGetValue((project, dependency), out var known)) return known;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>([project]);
        bool found = false;
        while (pending.TryPop(out var next) && !found)
        {
            if (!seen.Add(next) || !_projects.TryGetValue(next, out var model)) continue;
            foreach (var reference in model.References)
            {
                if (reference.Equals(dependency, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
                pending.Push(reference);
            }
        }
        return _dependencies[(project, dependency)] = found;
    }

    private void ResolveReferences()
    {
        var applications = new Dictionary<XamlCleanupDocument, (List<XamlCleanupDictionary> Applications, bool Unknown)>();
        foreach (var reference in _references)
        {
            _token.ThrowIfCancellationRequested();
            if (reference.IsDynamic)
            {
                _usedEverywhere.Add(reference.Key);
                continue;
            }
            var local = FindInFile(reference);
            _used.UnionWith(local.Forward);
            if (local.Found is { } found)
            {
                _used.Add(found);
                continue;
            }
            if (!applications.TryGetValue(reference.Document, out var hosts)) applications[reference.Document] = hosts = ApplicationsFor(reference.Document);
            bool foundInApplication = false, uncertain = local.Uncertain || hosts.Unknown;
            foreach (var application in hosts.Applications)
            {
                var search = new Search();
                if (Find(application, reference.Key, null, 0, search) && search.Found is { } declaration)
                {
                    _used.Add(declaration);
                    foundInApplication = true;
                }
                uncertain |= search.Uncertain;
            }
            // From a dictionary file, or from content loaded later, the lookup continues wherever that markup ends up at run time.
            if (!foundInApplication || reference.Document.IsDictionaryFile || reference.IsDeferred) _usedEverywhere.Add(reference.Key);
            ReportFailure(reference, local, uncertain, foundInApplication);
        }
    }

    // ------------------------------------------------------------------ Findings

    private void Add(XamlCleanupDocument document, string kind, string confidence, string subject, int start, int length, string reason,
        string? fix = null, (int Start, int End)? removal = null, XamlCleanupDocument? related = null, int relatedOffset = 0, bool identical = false)
    {
        var (line, column) = document.Position(start);
        string? projectName = document.Source.Projects.Select(path => _projects.GetValueOrDefault(path)?.Name).FirstOrDefault(name => name is not null);
        _findings.Add(new(kind, confidence, subject, document.Path, projectName, line, column, start, length, reason, fix, document.Hash,
            removal?.Start ?? -1, removal is { } span ? span.End - span.Start : 0,
            related?.Path, related is null ? 0 : related.Position(relatedOffset).Line, identical));
    }

    private string WithLimits(string reason) => _incomplete is null ? reason : reason + " Not certain: " + _incomplete + ".";

    private static string Short(string text) => text.Length <= 80 ? text : text[..80] + "…";
    private static string FileName(XamlCleanupDocument document) => System.IO.Path.GetFileName(document.Path);

    private static bool IsResourcesProperty(Element element) => element.LocalName.EndsWith(".Resources", StringComparison.Ordinal) && element.LocalName.IndexOf('.') > 0;
    private static bool IsMergedProperty(Element element) => element.LocalName == "ResourceDictionary.MergedDictionaries";
    private static bool IsDictionaryElement(Element element) => element.LocalName == "ResourceDictionary";

    private static bool IsKeyAttribute(XamlSyntax.Attribute attribute) => SplitName(attribute.Name) is { Local: "Key", Prefix.Length: > 0 } name
        && attribute.Owner.LookupNamespace(name.Prefix) == Language;

    private static bool IsNameAttribute(XamlSyntax.Attribute attribute)
    {
        var name = SplitName(attribute.Name);
        if (name.Local != "Name") return false;
        if (name.Prefix.Length > 0) return attribute.Owner.LookupNamespace(name.Prefix) == Language;
        return attribute.Owner.Namespace == Presentation && !attribute.Owner.LocalName.Contains('.');
    }

    private static string Unquote(string value) => value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0] ? value[1..^1] : value;

    /// <summary>Identifier-like words: what a name or a key written in some other value would look like.</summary>
    private static IEnumerable<string> Words(string text)
    {
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool word = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');
            if (word)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }

    /// <summary>Path-like words, such as "Dark.xaml" in "/Themes/Dark.xaml".</summary>
    private static IEnumerable<string> FileWords(string text)
    {
        if (!text.Contains(".xaml", StringComparison.OrdinalIgnoreCase)) yield break;
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool word = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.' or '-');
            if (word)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }
}
