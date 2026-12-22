using System.Net;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using ValueType = WpfStudio.Workspace.Xaml.XamlValueNormalizer.ValueType;
using Kinds = WpfStudio.Contracts.XamlRepeatedValueKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Finds the literal values a solution's XAML writes again and again: colours, thicknesses, corner radii, font sizes and families,
/// durations and sizes on the usual properties, and sets of attributes several elements of one type repeat. It reads markup only and
/// asks the cleanup analysis's resource graph what a key means at each place, so a value is matched to an existing resource only where
/// a StaticResource there would find that resource. A value that is itself a resource's definition is never an occurrence.
/// </summary>
internal sealed partial class XamlRepeatedValues
{
    /// <summary>A group never lists more places than this; the rest are still counted.</summary>
    private const int MaximumOccurrences = 2000;
    /// <summary>Elements of one type looked at for style candidates, and seed attribute sets per type.</summary>
    private const int MaximumElementsPerType = 4000, MaximumSeeds = 256, MinimumSetters = 3, MinimumStyled = 3;

    private readonly XamlCleanupInput _input;
    private readonly int _minimum;
    private readonly CancellationToken _token;
    private XamlCleanupAnalyzer _graph = null!;
    /// <summary>Keyed resources that are plain values, by the type they compare as and their normal value.</summary>
    private readonly Dictionary<(ValueType, string), List<(XamlCleanupDeclaration Declaration, ValueType Type)>> _values = [];
    private readonly Dictionary<XamlCleanupDeclaration, (ValueType Type, string Value)> _declared = [];
    /// <summary>Keys some DynamicResource names: their uses should stay dynamic.</summary>
    private readonly HashSet<string> _dynamicKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<(XamlCleanupDocument, Element?), HashSet<XamlCleanupDictionary>> _reachable = [];
    private readonly Dictionary<(XamlCleanupDocument, Element?, XamlCleanupDictionary?), List<XamlCleanupDictionary>?> _searchedBefore = [];
    /// <summary>Dictionaries that hold an implicit style, with the element names those styles are for.</summary>
    private readonly Dictionary<XamlCleanupDictionary, HashSet<string>> _implicitStyles = [];

    private XamlRepeatedValues(XamlCleanupInput input, int minimum, CancellationToken token)
    {
        _input = input;
        _minimum = Math.Max(2, minimum);
        _token = token;
    }

    /// <summary>One literal on one element, before grouping.</summary>
    private sealed record Found(XamlCleanupDocument Document, Element Element, XamlSyntax.Attribute Attribute, string Property, ValueType Type, string Kind, string Value);

    public static (IReadOnlyList<XamlRepeatedValueGroup> Groups, bool Truncated, IReadOnlyList<string> Limits) Find(XamlCleanupInput input, int minimumOccurrences,
        int maximumGroups, CancellationToken token)
    {
        var search = new XamlRepeatedValues(input, minimumOccurrences, token);
        return search.Run(Math.Clamp(maximumGroups, 1, 5000));
    }

    private (IReadOnlyList<XamlRepeatedValueGroup>, bool, IReadOnlyList<string>) Run(int maximumGroups)
    {
        _graph = XamlCleanupAnalyzer.Link(_input, _token);
        var limits = new List<string>();
        int broken = _graph.Documents.Count(document => !document.WellFormed);
        if (broken > 0) limits.Add(broken == 1 ? "1 XAML file is not well-formed XML, so its values are not looked at" : $"{broken} XAML files are not well-formed XML, so their values are not looked at");
        IndexResources();
        var documents = _graph.Documents.Where(document => document.WellFormed && InScope(document)).ToArray();
        var found = new List<Found>();
        foreach (var document in documents) found.AddRange(Literals(document));
        var groups = new List<XamlRepeatedValueGroup>();
        bool truncated = false;
        foreach (var group in found.GroupBy(item => (item.Kind, Type: XamlValueNormalizer.Comparable(item.Type), item.Value)))
        {
            _token.ThrowIfCancellationRequested();
            if (ValueGroup(group.Key.Kind, group.Key.Type, group.Key.Value, group.ToList(), ref truncated) is { } made) groups.Add(made);
        }
        groups.AddRange(StyleCandidates(documents, ref truncated));
        var order = Kinds.All.Select((kind, index) => (kind, index)).ToDictionary(item => item.kind, item => item.index);
        var sorted = groups.OrderByDescending(group => group.Occurrences.Count).ThenBy(group => group.ResourceKey is null ? 1 : 0)
            .ThenBy(group => order.GetValueOrDefault(group.Kind, 99)).ThenBy(group => group.Value, StringComparer.Ordinal).ToList();
        if (sorted.Count > maximumGroups) truncated = true;
        return (sorted.Take(maximumGroups).ToArray(), truncated, limits);
    }

    private bool InScope(XamlCleanupDocument document) =>
        _input.ScopeProject is null || document.Source.Projects.Contains(_input.ScopeProject, StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Resources

    private static readonly Regex DynamicReference = DynamicPattern();

    [GeneratedRegex(@"\{\s*(?:[A-Za-z_][\w\-]*:)?DynamicResource\s+(?:ResourceKey\s*=\s*)?(?<key>[^,{}\s]+)")]
    private static partial Regex DynamicPattern();

    private void IndexResources()
    {
        foreach (var document in _graph.Documents)
        {
            _token.ThrowIfCancellationRequested();
            foreach (var dictionary in document.Dictionaries.Values.Distinct())
            {
                foreach (var declaration in dictionary.Entries)
                {
                    if (ResourceValue(document.Text, declaration.Element) is not { } value) continue;
                    _declared[declaration] = value;
                    var key = (XamlValueNormalizer.Comparable(value.Type), value.Value);
                    (_values.TryGetValue(key, out var list) ? list : _values[key] = []).Add((declaration, value.Type));
                }
                foreach (var style in dictionary.Element.Children.Where(child => child.LocalName == "Style" && child.Attribute(Language, "Key") is null))
                    if (style.Attribute("TargetType")?.Value.Text is { Length: > 0 } type)
                        (_implicitStyles.TryGetValue(dictionary, out var types) ? types : _implicitStyles[dictionary] = new(StringComparer.Ordinal)).Add(TypeName(type));
            }
            foreach (var element in document.Elements)
                foreach (var attribute in element.Attributes)
                    if (attribute.Value.Text.Contains("DynamicResource", StringComparison.Ordinal))
                        foreach (Match match in DynamicReference.Matches(attribute.Value.Text)) _dynamicKeys.Add(match.Groups["key"].Value);
        }
    }

    /// <summary>"{x:Type Button}" and "Button" both name Button.</summary>
    private static string TypeName(string targetType)
    {
        var key = XamlRefactorings.ImplicitKey(targetType);
        return key["{x:Type ".Length..^1].Trim();
    }

    /// <summary>
    /// The value of a resource that is a plain value: a SolidColorBrush with only a literal Color, or a Color, Thickness, CornerRadius,
    /// FontFamily, Duration or Double written as text. Null for anything else, such as a brush with an Opacity.
    /// </summary>
    internal static (ValueType Type, string Value)? ResourceValue(string text, Element element)
    {
        if (element.Children.Any(child => !XamlSchemaService.IgnoredElement(child))) return null;
        bool OnlyKey(params string[] allowed) => element.Attributes.All(attribute => attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)
            || SplitName(attribute.Name) is { Prefix.Length: > 0, Local: "Key" or "Shared" } || allowed.Contains(attribute.Name));
        var local = element.LocalName;
        if (local == "SolidColorBrush")
            return element.Namespace is null or Presentation && OnlyKey("Color") && XamlValueNormalizer.Normalize(ValueType.Brush, element.Attribute("Color")?.Value.Text) is { } brush
                ? (ValueType.Brush, brush) : null;
        ValueType type = local switch
        {
            "Color" => ValueType.Color, "Thickness" => ValueType.Thickness, "CornerRadius" => ValueType.CornerRadius, "FontFamily" => ValueType.FontFamily,
            "Duration" => ValueType.Duration, "Double" => ValueType.Double, _ => ValueType.None
        };
        if (type == ValueType.None || !OnlyKey()) return null;
        // sys:Double is the System type; the others are WPF's.
        if (type == ValueType.Double ? element.Namespace is not { } ns || !ns.Contains("System", StringComparison.Ordinal) : element.Namespace is not (null or Presentation)) return null;
        if (element.EndTagStart is not { } end || end < element.StartTagEnd) return null;
        return XamlValueNormalizer.Normalize(type, WebUtility.HtmlDecode(text[element.StartTagEnd..end])) is { } value ? (type, value) : null;
    }

    /// <summary>Whether a dictionary entry is a value of its own, whose attributes define it rather than use something.</summary>
    internal static bool IsValueEntry(Element entry)
    {
        var name = entry.LocalName;
        return name is "Color" or "Thickness" or "CornerRadius" or "FontFamily" or "Duration" or "Double" or "Single" or "Int32" or "String" or "Boolean" or "GridLength"
            or "Pen" or "GradientStop" or "GradientStopCollection" or "TimeSpan"
            || name.EndsWith("Brush", StringComparison.Ordinal) || name.EndsWith("Geometry", StringComparison.Ordinal) || name.EndsWith("Effect", StringComparison.Ordinal)
            || name.EndsWith("Drawing", StringComparison.Ordinal);
    }

    private HashSet<XamlCleanupDictionary> Reachable(XamlCleanupDocument document, Element element)
    {
        var holder = Holder(document, element);
        if (!_reachable.TryGetValue((document, holder), out var reached)) _reachable[(document, holder)] = reached = _graph.Reachable(document, holder ?? element);
        return reached;
    }

    /// <summary>Above the nearest element that has resources of its own, every place reaches the same dictionaries in the same order.</summary>
    private static Element? Holder(XamlCleanupDocument document, Element element)
    {
        Element? holder = element;
        while (holder is not null && !document.Dictionaries.ContainsKey(holder) && !holder.Children.Any(XamlCleanupAnalyzer.IsResources)) holder = holder.Parent;
        return holder;
    }

    /// <summary>
    /// The dictionaries with keys that a lookup at each place searches before <paramref name="destination"/>'s own entries (before the
    /// file root's resources when it is null), with the places each comes first for. A new resource's key must not be one of theirs there.
    /// </summary>
    private void AddShadows(Dictionary<XamlCleanupDictionary, List<int>> shadows, XamlCleanupDocument document, Element element, XamlCleanupDictionary? destination, int index)
    {
        var holder = Holder(document, element);
        if (!_searchedBefore.TryGetValue((document, holder, destination), out var searched))
            _searchedBefore[(document, holder, destination)] = searched = _graph.SearchedBefore(document, holder ?? element, destination);
        foreach (var dictionary in searched ?? [])
            (shadows.TryGetValue(dictionary, out var places) ? places : shadows[dictionary] = []).Add(index);
    }

    private static List<XamlRepeatedValueShadow> Shadows(Dictionary<XamlCleanupDictionary, List<int>> shadows) =>
        [.. shadows.Select(shadow => new XamlRepeatedValueShadow(shadow.Key.Describe(), [.. shadow.Key.ByKey.Keys], shadow.Value))];

    // ------------------------------------------------------------------ Literals

    /// <summary>The property an attribute sets: its own name, or for a Setter's Value, the last part of the Setter's Property.</summary>
    internal static string? PropertyOf(XamlSyntax.Attribute attribute)
    {
        if (attribute.Name.Contains(':') || attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)) return null;
        if (attribute.Name == "Value" && attribute.Owner.LocalName == "Setter")
            return attribute.Owner.Attribute("Property")?.Value.Text.Trim() is { Length: > 0 } property && !property.StartsWith('{') && !property.Contains(':')
                ? property.Split('.')[^1] : null;
        return attribute.Name.Contains('.') ? null : attribute.Name;
    }

    /// <summary>Width and Height of row and column definitions and of data grid columns are grid lengths, not sizes.</summary>
    private static bool IsGridLength(XamlSyntax.Attribute attribute)
    {
        static bool Grid(string type) => type.EndsWith("Definition", StringComparison.Ordinal) || type.EndsWith("Column", StringComparison.Ordinal);
        var owner = attribute.Owner;
        if (owner.LocalName != "Setter") return Grid(owner.LocalName);
        for (var current = owner.Parent; current is not null; current = current.Parent)
            if (current.LocalName == "Style") return current.Attribute("TargetType")?.Value.Text is { } type && Grid(TypeName(type));
        return false;
    }

    /// <summary>
    /// What an attribute's literal is as a repeated value, or null when it is none: a property this search looks at, a value of its
    /// type that is not zero or transparent, outside a resource that is itself a value.
    /// </summary>
    internal static (string Property, ValueType Type, string Kind, string Value)? Literal(XamlSyntax.Attribute attribute)
    {
        if (PropertyOf(attribute) is not { } property) return null;
        var (type, kind) = XamlValueNormalizer.PropertyKind(property);
        if (type == ValueType.None || kind == Kinds.Size && IsGridLength(attribute)) return null;
        if (XamlValueNormalizer.Normalize(type, attribute.Value.Text) is not { } value || XamlValueNormalizer.IsTrivial(type, value)) return null;
        return (property, type, kind, value);
    }

    private IEnumerable<Found> Literals(XamlCleanupDocument document)
    {
        _token.ThrowIfCancellationRequested();
        foreach (var element in document.Elements)
        {
            if (XamlSchemaService.IgnoredElement(element) || XamlCleanupAnalyzer.InDictionaryEntry(element, IsValueEntry)) continue;
            foreach (var attribute in element.Attributes)
                if (Literal(attribute) is { } literal)
                    yield return new(document, element, attribute, literal.Property, literal.Type, literal.Kind, literal.Value);
        }
    }

    // ------------------------------------------------------------------ Value groups

    private XamlRepeatedValueGroup? ValueGroup(string kind, ValueType compared, string value, List<Found> items, ref bool truncated)
    {
        // Resources of this value the kind can use: a colour is a brush or a Color, a size or font size a Double.
        var candidates = (_values.GetValueOrDefault((compared, value)) ?? []).Where(candidate => Compatible(kind, candidate.Type)).ToArray();
        // A value an existing resource holds is worth changing from its second place on; any other from the minimum.
        if (items.Count < (candidates.Length > 0 ? 2 : _minimum)) return null;
        if (items.Count > MaximumOccurrences)
        {
            truncated = true;
            items = items.Take(MaximumOccurrences).ToList();
        }
        var occurrences = items.Select(item => Occurrence(item.Document, item.Attribute.ValueStart, item.Attribute.ValueEnd - item.Attribute.ValueStart, item.Property,
            item.Element.LocalName, item.Document.Text[item.Attribute.ValueStart..item.Attribute.ValueEnd])).ToArray();

        var targets = new List<(XamlRepeatedValueTarget Target, int Reach, int Order)>();
        XamlCleanupDeclaration? best = null;
        int bestReach = 0;
        foreach (var (declaration, type) in candidates)
        {
            var excluded = new List<XamlRepeatedValueExclusion>();
            for (int i = 0; i < items.Count; i++)
                if (ExistingProblem(items[i], declaration, type) is { } reason) excluded.Add(new(i, reason));
            int reach = items.Count - excluded.Count;
            if (reach == 0) continue;
            if (reach > bestReach) (best, bestReach) = (declaration, reach);
            targets.Add((new XamlRepeatedValueTarget("existing:" + Describe(declaration), $"Use '{declaration.Key}' ({declaration.Dictionary.Describe()})",
                declaration.Document.Path, [], excluded, declaration.Key, _dynamicKeys.Contains(declaration.Key)), reach, 0));
        }
        if (targets.Count == 0 && items.Count < _minimum) return null;
        var places = items.Select(item => (item.Document, item.Element, Relative: IsRelativePath(item.Property, item.Attribute.Value.Text))).ToList();
        targets.AddRange(NewTargets(places));
        var ordered = targets.OrderBy(target => target.Order).ThenByDescending(target => target.Reach).Select(target => target.Target).ToArray();
        if (ordered.Length == 0) return null;

        var property = items.GroupBy(item => item.Property).OrderByDescending(same => same.Count()).First().Key;
        var mostly = items.GroupBy(item => item.Type).OrderByDescending(same => same.Count()).First().Key;
        var sample = items[0].Attribute.Value.Text;
        var keys = ordered.Where(target => target.ExistingKey is null).SelectMany(TakenKeys).ToHashSet(StringComparer.Ordinal);
        var suggested = Unique(XamlValueNormalizer.SuggestKey(kind, mostly, property, value, sample), keys);
        var (line, _) = best is null ? (0, 0) : best.Document.Position(best.Element.Start);
        return new($"{kind}|{value}", kind, value, XamlValueNormalizer.Display(compared == ValueType.Color ? mostly : compared, value, sample), occurrences,
            suggested, ordered, best?.Key, best?.Document.Path, line);
    }

    private static bool Compatible(string kind, ValueType resource) => kind switch
    {
        Kinds.Color => resource is ValueType.Brush or ValueType.Color,
        Kinds.FontSize or Kinds.Size => resource == ValueType.Double,
        Kinds.Thickness => resource == ValueType.Thickness,
        Kinds.CornerRadius => resource == ValueType.CornerRadius,
        Kinds.FontFamily => resource == ValueType.FontFamily,
        Kinds.Duration => resource == ValueType.Duration,
        _ => false
    };

    /// <summary>Why the literal cannot become a StaticResource to <paramref name="declaration"/>, or null when it can.</summary>
    private string? ExistingProblem(Found item, XamlCleanupDeclaration declaration, ValueType type)
    {
        if (item.Type == ValueType.Color && type == ValueType.Brush) return $"{item.Property} takes a Color, and '{declaration.Key}' is a brush.";
        if (item.Type == ValueType.Brush && type == ValueType.Color) return $"{item.Property} takes a brush, and '{declaration.Key}' is a Color.";
        var found = _graph.ResolveStatic(item.Document, item.Element, item.Attribute.ValueStart, declaration.Key);
        if (found is null) return $"'{declaration.Key}' is declared in {declaration.Dictionary.Describe()}, which a StaticResource here cannot reach.";
        if (found != declaration && !(_declared.TryGetValue(found, out var other) && other == _declared[declaration]))
            return $"Here '{declaration.Key}' means the one in {found.Dictionary.Describe()}, which has another value.";
        if (IsRelativePath(item.Property, item.Attribute.Value.Text) && !SameFolder(item.Document.Path, declaration.Document.Path))
            return $"{item.Property} is a path relative to this file, and '{declaration.Key}' is declared in another folder.";
        return null;
    }

    private static string Describe(XamlCleanupDeclaration declaration) => declaration.Document.Path + "#" + declaration.Element.Start;

    /// <summary>
    /// The dictionaries a new resource can be written to: each file's own resources, every App.xaml some of the places belong to, and
    /// every dictionary file some of them reach through a merge. Each says which places a StaticResource could not reach it from.
    /// </summary>
    private IEnumerable<(XamlRepeatedValueTarget Target, int Reach, int Order)> NewTargets(IReadOnlyList<(XamlCleanupDocument Document, Element Element, bool Relative)> places)
    {
        var files = places.Select(place => place.Document).Distinct().ToArray();
        var ownKeys = files.SelectMany(file => OwnDictionary(file)?.ByKey.Keys.AsEnumerable() ?? []).Distinct(StringComparer.Ordinal).ToArray();
        var ownExcluded = new List<XamlRepeatedValueExclusion>();
        var ownShadows = new Dictionary<XamlCleanupDictionary, List<int>>();
        for (int i = 0; i < places.Count; i++)
        {
            if (OwnDictionary(places[i].Document) is null && !CanAddResources(places[i].Document))
                ownExcluded.Add(new(i, $"{Path.GetFileName(places[i].Document.Path)} cannot take resources of its own."));
            else AddShadows(ownShadows, places[i].Document, places[i].Element, OwnDictionary(places[i].Document), i);
        }
        var ownLabel = files.Length == 1 ? $"This file's resources ({Path.GetFileName(files[0].Path)})" : $"Each file's own resources ({files.Length} files)";
        if (ownExcluded.Count < places.Count)
            yield return (new XamlRepeatedValueTarget("own", ownLabel, files.Length == 1 ? files[0].Path : null, ownKeys, ownExcluded, Shadows: Shadows(ownShadows)),
                places.Count - ownExcluded.Count, 3);

        var reached = places.Select(place => Reachable(place.Document, place.Element)).ToArray();
        var applications = places.SelectMany(place => _graph.ApplicationDictionaries(place.Document)).Distinct().ToArray();
        foreach (var application in applications)
        {
            var excluded = new List<XamlRepeatedValueExclusion>();
            var shadows = new Dictionary<XamlCleanupDictionary, List<int>>();
            var appFile = Path.GetFileName(application.Document.Path);
            for (int i = 0; i < places.Count; i++)
            {
                if (!_graph.ApplicationDictionaries(places[i].Document).Contains(application))
                    excluded.Add(new(i, $"{Path.GetFileName(places[i].Document.Path)} does not belong to the application of {appFile}."));
                else if (places[i].Relative && !SameFolder(places[i].Document.Path, application.Document.Path))
                    excluded.Add(new(i, $"The value is a path relative to this file, and {appFile} is in another folder."));
                else AddShadows(shadows, places[i].Document, places[i].Element, application, i);
            }
            if (excluded.Count < places.Count)
                yield return (new XamlRepeatedValueTarget("app:" + application.Document.Path, $"{appFile} ({ProjectName(application.Document)}, the whole application)",
                    application.Document.Path, [.. application.ByKey.Keys], excluded, Shadows: Shadows(shadows)), places.Count - excluded.Count, 1);
        }
        var dictionaries = reached.SelectMany(set => set).Select(dictionary => dictionary.Document)
            .Where(document => document.IsDictionaryFile && document.RootDictionary is { Uncertain: false } && document.WellFormed).Distinct()
            .OrderBy(document => document.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var file in dictionaries)
        {
            var root = file.RootDictionary!;
            var excluded = new List<XamlRepeatedValueExclusion>();
            var shadows = new Dictionary<XamlCleanupDictionary, List<int>>();
            var name = Path.GetFileName(file.Path);
            for (int i = 0; i < places.Count; i++)
            {
                if (!reached[i].Contains(root) && places[i].Document != file)
                    excluded.Add(new(i, $"{name} is not merged into {Path.GetFileName(places[i].Document.Path)} or into its application."));
                else if (places[i].Relative && !SameFolder(places[i].Document.Path, file.Path))
                    excluded.Add(new(i, $"The value is a path relative to this file, and {name} is in another folder."));
                else AddShadows(shadows, places[i].Document, places[i].Element, root, i);
            }
            if (excluded.Count < places.Count)
                yield return (new XamlRepeatedValueTarget("file:" + file.Path, (file.Source.ResourcePath ?? name).Replace('\\', '/'), file.Path, [.. root.ByKey.Keys], excluded,
                    Shadows: Shadows(shadows)), places.Count - excluded.Count, 2);
        }
    }

    /// <summary>The dictionary of the file's root element: a dictionary file itself, or the root's Resources.</summary>
    private static XamlCleanupDictionary? OwnDictionary(XamlCleanupDocument document) =>
        document.RootDictionary ?? document.Dictionaries.Values.FirstOrDefault(dictionary => dictionary.Owner == document.Root && !dictionary.IsMergedChild);

    /// <summary>Whether a root element without resources can be given some: any element but a few that hold none.</summary>
    private static bool CanAddResources(XamlCleanupDocument document) =>
        document.Root is { } root && root.Attribute("Resources") is null && root.LocalName is not ("ResourceDictionary" or "Style" or "ControlTemplate" or "DataTemplate");

    private string? ProjectName(XamlCleanupDocument document) =>
        document.Source.Projects.Select(path => _input.Projects.FirstOrDefault(project => project.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Name)
            .FirstOrDefault(name => name is not null) ?? Path.GetFileNameWithoutExtension(document.Source.Projects.FirstOrDefault() ?? document.Path);

    private XamlRepeatedValueOccurrence Occurrence(XamlCleanupDocument document, int start, int length, string property, string element, string text, string? excluded = null)
    {
        var (line, column) = document.Position(start);
        return new(document.Path, ProjectName(document), line, column, start, length, property, element, text, document.Hash, excluded);
    }

    private static bool SameFolder(string first, string second) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(first)), Path.GetDirectoryName(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static bool IsRelativePath(string property, string value) => XamlRefactorings.IsRelativePathValue(property, value);

    /// <summary>The keys a new resource written to the target should not have: its dictionary's, and those of dictionaries searched before it.</summary>
    private static IEnumerable<string> TakenKeys(XamlRepeatedValueTarget target) => target.Keys.Concat((target.Shadows ?? []).SelectMany(shadow => shadow.Keys));

    internal static string Unique(string preferred, IReadOnlyCollection<string> keys)
    {
        var key = preferred;
        for (int number = 2; keys.Contains(key); number++) key = preferred + number;
        return key;
    }

    // ------------------------------------------------------------------ Style candidates

    /// <summary>An element that could take a style, with the attributes a style could set, written <c>Name=Value</c>.</summary>
    private sealed record Styled(XamlCleanupDocument Document, Element Element, HashSet<string> Pairs, int Index);

    /// <summary>
    /// Sets of at least three identical attributes that at least three elements of one type share. Each element's attributes that are
    /// shared often enough form a seed; seeds and their pairwise overlaps are the candidate sets, and of those that the same elements
    /// share, only the largest is kept.
    /// </summary>
    private IEnumerable<XamlRepeatedValueGroup> StyleCandidates(IReadOnlyList<XamlCleanupDocument> documents, ref bool truncated)
    {
        var byType = new Dictionary<string, List<Styled>>(StringComparer.Ordinal);
        foreach (var document in documents)
            foreach (var element in document.Elements)
            {
                if (!CanStyle(document, element)) continue;
                var pairs = element.Attributes.Where(attribute => !attribute.Name.Contains(':') && !attribute.Name.Contains('.') && !attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)
                        && attribute.Name is not ("Name" or "Style") && XamlRefactorings.CanBeSetter(attribute.Name, attribute.Value.Text))
                    .Select(attribute => attribute.Name + "=" + document.Text[attribute.ValueStart..attribute.ValueEnd]).ToHashSet(StringComparer.Ordinal);
                if (pairs.Count < MinimumSetters) continue;
                var list = byType.TryGetValue(element.Name, out var known) ? known : byType[element.Name] = [];
                if (list.Count >= MaximumElementsPerType)
                {
                    truncated = true;
                    continue;
                }
                list.Add(new(document, element, pairs, list.Count));
            }
        var results = new List<XamlRepeatedValueGroup>();
        foreach (var (type, elements) in byType)
        {
            _token.ThrowIfCancellationRequested();
            if (elements.Count < MinimumStyled) continue;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var element in elements) foreach (var pair in element.Pairs) counts[pair] = counts.GetValueOrDefault(pair) + 1;
            var seeds = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var element in elements)
            {
                var shared = element.Pairs.Where(pair => counts[pair] >= MinimumStyled).Order(StringComparer.Ordinal).ToArray();
                if (shared.Length >= MinimumSetters && seeds.Count < MaximumSeeds) seeds.TryAdd(string.Join("\n", shared), shared);
            }
            var sets = new Dictionary<string, string[]>(seeds, StringComparer.Ordinal);
            var seedList = seeds.Values.ToArray();
            for (int i = 0; i < seedList.Length; i++)
                for (int j = i + 1; j < seedList.Length; j++)
                {
                    var overlap = seedList[i].Intersect(seedList[j], StringComparer.Ordinal).ToArray();
                    if (overlap.Length >= MinimumSetters) sets.TryAdd(string.Join("\n", overlap), overlap);
                }
            // Of the sets the same elements share, the largest.
            var bySupport = new Dictionary<string, (string[] Set, Styled[] Elements)>(StringComparer.Ordinal);
            foreach (var set in sets.Values)
            {
                _token.ThrowIfCancellationRequested();
                var supporters = elements.Where(element => set.All(element.Pairs.Contains)).ToArray();
                if (supporters.Length < MinimumStyled) continue;
                var signature = string.Join(",", supporters.Select(element => element.Index));
                if (!bySupport.TryGetValue(signature, out var known) || known.Set.Length < set.Length) bySupport[signature] = (set, supporters);
            }
            foreach (var (set, supporters) in bySupport.Values.OrderByDescending(candidate => candidate.Elements.Length * candidate.Set.Length).Take(20))
                results.Add(StyleGroup(type, set, supporters));
        }
        return results;
    }

    private static readonly string[] Unstyled = ["Definition", "Brush", "Animation", "KeyFrame", "Transform", "Trigger", "Geometry", "Effect", "Stop", "Storyboard",
        "Setter", "Condition", "Binding", "Extension", "Template", "Collection", "Converter", "Behavior", "Action"];

    /// <summary>Elements a style can be written for here: WPF's own element types, in a view's content rather than in a dictionary's entries.</summary>
    private static bool CanStyle(XamlCleanupDocument document, Element element)
    {
        if (element == document.Root || element.Parent is not { } parent || element.LocalName.Contains('.') || element.Name.Contains(':')) return false;
        if (XamlSchemaService.IgnoredElement(element) || XamlCleanupAnalyzer.IsResources(parent) || element.Attribute(Language, "Key") is not null) return false;
        if (element.Namespace != Presentation || element.LocalName is "Style" or "ResourceDictionary" or "VisualState" or "VisualStateGroup" or "VisualTransition"
            or "Color" or "Thickness" or "Double" or "String" or "Run" or "LineBreak" or "ColumnDefinition" or "RowDefinition") return false;
        return !Unstyled.Any(suffix => element.LocalName.EndsWith(suffix, StringComparison.Ordinal)) && element.Attribute("Style") is null;
    }

    private XamlRepeatedValueGroup StyleGroup(string type, string[] set, Styled[] elements)
    {
        var occurrences = elements.Select(item => Occurrence(item.Document, item.Element.NameStart, item.Element.NameLength, "", type, "", ImplicitStyleProblem(item, type))).ToArray();
        var places = elements.Select(item => (item.Document, item.Element, Relative: false)).ToList();
        var targets = NewTargets(places).OrderBy(target => target.Order).ThenByDescending(target => target.Reach).Select(target => target.Target).ToArray();
        var keys = targets.SelectMany(TakenKeys).ToHashSet(StringComparer.Ordinal);
        var properties = set.Select(pair => pair[..pair.IndexOf('=')]).ToArray();
        return new($"{Kinds.Style}|{type}|{string.Join(";", set)}", Kinds.Style, string.Join(";", set),
            $"{type}: {string.Join(", ", set.Select(pair => pair.Replace("=", " = ", StringComparison.Ordinal)))}", occurrences,
            Unique(type + "Style", keys), targets, TargetType: type, Properties: set);
    }

    /// <summary>
    /// An element without a Style of its own takes the nearest implicit style for its type; a keyed style would replace that one, so
    /// such an element is left to extract style at the caret, which bases the new style on it.
    /// </summary>
    private string? ImplicitStyleProblem(Styled item, string type)
    {
        foreach (var dictionary in Reachable(item.Document, item.Element))
            if (_implicitStyles.TryGetValue(dictionary, out var types) && types.Contains(type))
                return $"It takes the implicit {type} style from {dictionary.Describe()}, which a keyed style would replace. Extract a style at the caret instead: it bases the new style on that one.";
        return null;
    }
}
