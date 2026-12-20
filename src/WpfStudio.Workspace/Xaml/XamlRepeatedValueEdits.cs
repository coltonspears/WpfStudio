using System.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using ValueType = WpfStudio.Workspace.Xaml.XamlValueNormalizer.ValueType;
using Kinds = WpfStudio.Contracts.XamlRepeatedValueKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>A resource of the same value as the literal at the caret, which a StaticResource there finds.</summary>
internal sealed record XamlResourceUse(XamlRefactoringOffer Offer, string Kind, string Value, string Key);

/// <summary>
/// The edits of the repeated-values search: literals become StaticResource or DynamicResource references to an existing resource or to
/// one written into a chosen dictionary, and identical attribute sets become a style, as extract to resource and extract to style write
/// them. At the caret, a literal that equals a resource in reach can use it.
/// </summary>
internal static partial class XamlRefactorings
{
    private static readonly ValueKind DurationKind = new("Duration", "Duration");

    /// <summary>Whether a value names a file relative to the markup it is in, which another folder would resolve elsewhere.</summary>
    internal static bool IsRelativePathValue(string property, string value) => IsRelativePath(property, value);

    /// <summary>Whether an attribute is one a shared style could set: not an event, the element's own data, a binding or other extension, or a relative path.</summary>
    internal static bool CanBeSetter(string name, string value) =>
        !LooksLikeEvent(name) && !ElementData.Contains(name) && !LayoutPlacement.Contains(name) && !LooksLikeExtension(value) && !IsRelativePath(name, value);

    /// <summary>Where an element sits rather than how it looks: these differ from element to element even when they happen to match.</summary>
    private static readonly HashSet<string> LayoutPlacement = new(StringComparer.Ordinal) { "Width", "Height", "HorizontalAlignment", "VerticalAlignment" };

    // ------------------------------------------------------------------ Repeated values

    /// <summary>
    /// The edit for the chosen occurrences of a repeated value or style candidate. <paramref name="read"/> gives a file's current text and
    /// version (0 for one only on disk), or null when it cannot be read. An occurrence whose file changed since the search refuses the
    /// whole edit; one the chosen target cannot take is left as it is and named in the warnings.
    /// </summary>
    public static XamlRefactoringResult ApplyRepeatedValues(XamlRepeatedValueEditRequest request, Func<string, (string Text, long Version)?> read, CancellationToken token = default)
    {
        var group = request.Group;
        if (group.Targets.FirstOrDefault(target => target.Id == request.TargetId) is not { } chosenTarget) return Failed("Choose where the resource goes.");
        var excluded = chosenTarget.Excluded.Select(exclusion => exclusion.Occurrence).ToHashSet();
        var picked = request.Occurrences.Distinct().Where(index => index >= 0 && index < group.Occurrences.Count).Order().ToArray();
        var servable = picked.Where(index => !excluded.Contains(index) && group.Occurrences[index].Excluded is null).ToArray();
        // Where a nearer dictionary already has the new key, a reference there would find that resource instead.
        var shadowed = chosenTarget.ShadowedBy(request.Key).GroupBy(exclusion => exclusion.Occurrence).ToDictionary(same => same.Key, same => same.First().Reason);
        var chosen = servable.Where(index => !shadowed.ContainsKey(index)).ToArray();
        if (chosen.Length == 0)
            return Failed(servable.Length > 0 ? $"{shadowed[servable[0]]} Choose another key." : "Tick at least one place this target can serve.");
        var documents = new Dictionary<string, Document>(StringComparer.OrdinalIgnoreCase);
        Document Load(string path)
        {
            path = Path.GetFullPath(path);
            if (documents.TryGetValue(path, out var known)) return known;
            var name = Path.GetFileName(path);
            if (read(path) is not { } current) throw new RefactoringException($"{name} could not be read. Search again.");
            var document = Read(new XamlRefactoringInput(path, current.Text, current.Version, 0), token)
                ?? throw new RefactoringException($"{name} is not well-formed XML now. Fix it and search again.");
            return documents[path] = document;
        }
        try
        {
            foreach (var index in chosen)
            {
                var occurrence = group.Occurrences[index];
                if (Hash(Load(occurrence.Path).Text) != occurrence.TextHash) throw new RefactoringException($"{Path.GetFileName(occurrence.Path)} changed since the search. Search again.");
            }
            var warnings = new List<string>();
            if (picked.Length > servable.Length) warnings.Add($"{Plural(picked.Length - servable.Length, "place")} {(picked.Length - servable.Length == 1 ? "stays" : "stay")} as written: {chosenTarget.Label} cannot serve {(picked.Length - servable.Length == 1 ? "it" : "them")}.");
            if (servable.Length > chosen.Length)
                warnings.Add($"{Plural(servable.Length - chosen.Length, "place")} {(servable.Length - chosen.Length == 1 ? "stays" : "stay")} as written. {shadowed[servable.First(shadowed.ContainsKey)]}");
            var first = Load(group.Occurrences[chosen[0]].Path);
            var edits = new EditSet(first);
            if (group.Kind == Kinds.Style) RepeatedStyle(request, chosenTarget, chosen, Load, edits, warnings);
            else RepeatedValue(request, chosenTarget, chosen, Load, edits, warnings);
            edits.Warnings.AddRange(warnings);
            foreach (var document in documents.Values)
                if (document.Root.LookupNamespace("") is not (null or Presentation)) edits.Warnings.Add($"{Path.GetFileName(document.Path)}'s default namespace is not WPF's; check the references written there.");
            return edits.Result();
        }
        catch (RefactoringException exception)
        {
            return Failed(exception.Message);
        }
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>The attribute an occurrence names in its file as it is now.</summary>
    private static XamlSyntax.Attribute AttributeAt(Document document, XamlRepeatedValueOccurrence occurrence) =>
        document.Elements.SelectMany(element => element.Attributes).FirstOrDefault(attribute => attribute.ValueStart == occurrence.Start && attribute.ValueEnd == occurrence.Start + occurrence.Length)
            ?? throw new RefactoringException($"{Path.GetFileName(occurrence.Path)} changed since the search. Search again.");

    /// <summary>The dictionary a new resource goes to in one file: the root's resources, created when missing.</summary>
    private static ResourceTarget RootTarget(Document document, string label) =>
        Targets(document, null).FirstOrDefault(target => target.Id == "root")
            ?? throw new RefactoringException($"{label} cannot take another resource as plain markup: it has a Source, code-behind or text of its own. Choose another place.");

    /// <summary>
    /// The places to write a new resource to and the occurrences each serves: for "own", every file's root resources for that file's
    /// occurrences; otherwise one dictionary for all of them.
    /// </summary>
    private static List<(ResourceTarget Target, int[] Occurrences)> NewResourceTargets(XamlRepeatedValueGroup group, XamlRepeatedValueTarget target, int[] chosen, Func<string, Document> load)
    {
        if (target.Id == "own")
            return chosen.GroupBy(index => Path.GetFullPath(group.Occurrences[index].Path), StringComparer.OrdinalIgnoreCase)
                .Select(file => (RootTarget(load(file.Key), Path.GetFileName(file.Key)), file.ToArray())).ToList();
        if (target.Path is not { } path || !(target.Id.StartsWith("app:", StringComparison.Ordinal) || target.Id.StartsWith("file:", StringComparison.Ordinal)))
            throw new RefactoringException("Choose where the resource goes.");
        return [(RootTarget(load(path), target.Label), chosen)];
    }

    private static bool SamePath(string first, string second) => string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static void RepeatedValue(XamlRepeatedValueEditRequest request, XamlRepeatedValueTarget target, int[] chosen, Func<string, Document> load, EditSet edits, List<string> warnings)
    {
        var group = request.Group;
        var literals = chosen.Select(index =>
        {
            var occurrence = group.Occurrences[index];
            var document = load(occurrence.Path);
            var attribute = AttributeAt(document, occurrence);
            if (XamlRepeatedValues.Literal(attribute) is not { } literal || literal.Kind != group.Kind || literal.Value != group.Value)
                throw new RefactoringException($"{Path.GetFileName(occurrence.Path)} changed since the search. Search again.");
            return (Index: index, Occurrence: occurrence, Document: document, Attribute: attribute, literal.Type);
        }).ToList();
        bool duration = group.Kind == Kinds.Duration;
        int forced = 0, noDynamic = 0, colors = 0;
        void Refer(Document document, XamlSyntax.Attribute attribute, string key, bool dynamic, bool wanted)
        {
            if (dynamic && duration)
            {
                noDynamic++;
                return;
            }
            if (dynamic && !wanted) forced++;
            edits.Add(document.Path, document.Text, document.Input.Version,
                new TextEdit(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, $"{{{(dynamic ? "DynamicResource" : "StaticResource")} {key}}}"));
        }
        if (target.ExistingKey is { } existing)
        {
            bool dynamic = (request.Dynamic || target.Dynamic) && !duration;
            foreach (var literal in literals) Refer(literal.Document, literal.Attribute, existing, dynamic, true);
            if ((request.Dynamic || target.Dynamic) && duration) warnings.Add("An animation's Duration cannot be a DynamicResource, so these use StaticResource.");
        }
        else
        {
            var key = request.Key?.Trim() ?? "";
            // A brush cannot be a Color, so a new resource for a colour group is a Color only when every chosen place takes one.
            bool colorResource = group.Kind == Kinds.Color && literals.All(literal => literal.Type == ValueType.Color);
            if (group.Kind == Kinds.Color && !colorResource)
            {
                colors = literals.RemoveAll(literal => literal.Type == ValueType.Color);
                if (literals.Count == 0) throw new RefactoringException("Tick at least one place this target can serve.");
            }
            var kind = group.Kind switch
            {
                Kinds.Color => colorResource ? ColorKind : Brush,
                Kinds.Thickness => ThicknessKind,
                Kinds.CornerRadius => CornerRadiusKind,
                Kinds.FontSize or Kinds.Size => DoubleKind,
                Kinds.FontFamily => FontFamilyKind,
                Kinds.Duration => DurationKind,
                _ => throw new RefactoringException("This kind of value cannot become a resource.")
            };
            var served = literals.Select(literal => literal.Index).ToArray();
            foreach (var (place, indexes) in NewResourceTargets(group, target, served, load))
            {
                if (ValidateKey(key, place) is { } problem) throw new RefactoringException(problem);
                var mine = literals.Where(literal => indexes.Contains(literal.Index)).ToArray();
                var sample = mine[0];
                var namespaces = new Namespaces(place);
                var x = namespaces.For(Language, "x");
                var element = kind.IsSystem ? namespaces.For(SystemNamespace, "sys", SystemNamespaces) + ":" + kind.Element
                    : (namespaces.For(Presentation, "wpf") is { Length: > 0 } wpf ? wpf + ":" : "") + kind.Element;
                var raw = Raw(sample.Document, sample.Attribute).Trim();
                var entry = kind == Brush
                    ? $"<{element} {X(x)}Key=\"{key}\" Color=\"{raw.Replace("\"", "&quot;", StringComparison.Ordinal)}\" />"
                    : $"<{element} {X(x)}Key=\"{key}\">{EscapeText(sample.Attribute.Value.Text.Trim())}</{element}>";
                var uses = mine.Where(literal => SamePath(literal.Document.Path, place.In.Path)).Select(literal => literal.Attribute.ValueStart).ToArray();
                var placement = PlaceEntry(place, entry, uses);
                edits.Add(place.In.Path, place.In.Text, place.In.Input.Version, placement);
                namespaces.AddTo(edits);
                foreach (var literal in mine)
                {
                    // In the dictionary's own file the entry must come first; elsewhere the search checked that the dictionary is in reach.
                    bool later = SamePath(literal.Document.Path, place.In.Path) && placement.Start >= literal.Attribute.ValueStart;
                    Refer(literal.Document, literal.Attribute, key, request.Dynamic || later, request.Dynamic);
                }
            }
        }
        if (colors > 0) warnings.Add($"{Plural(colors, "Color property")} cannot take a brush, so {(colors == 1 ? "it stays" : "they stay")} as written.");
        if (forced > 0) warnings.Add($"{Plural(forced, "use")} {(forced == 1 ? "comes" : "come")} before the resource is declared, so {(forced == 1 ? "it uses" : "they use")} DynamicResource.");
        if (noDynamic > 0) warnings.Add($"{Plural(noDynamic, "duration")} would need a DynamicResource, which an animation cannot take, so {(noDynamic == 1 ? "it stays" : "they stay")} as written.");
    }

    /// <summary>Text for element content.</summary>
    private static string EscapeText(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal);

    /// <summary>One style for every chosen element, written and applied as extract to style does for one.</summary>
    private static void RepeatedStyle(XamlRepeatedValueEditRequest request, XamlRepeatedValueTarget target, int[] chosen, Func<string, Document> load, EditSet edits, List<string> warnings)
    {
        var group = request.Group;
        if (group.TargetType is not { Length: > 0 } type || group.Properties is not { Count: > 0 } pairs || target.ExistingKey is not null) throw new RefactoringException("This style candidate is incomplete. Search again.");
        var setters = pairs.Select(pair => (Property: pair[..pair.IndexOf('=')], Value: pair[(pair.IndexOf('=') + 1)..])).ToArray();
        var elements = chosen.Select(index =>
        {
            var occurrence = group.Occurrences[index];
            var document = load(occurrence.Path);
            var element = document.Elements.FirstOrDefault(element => element.NameStart == occurrence.Start && element.Name == type);
            var attributes = element is null ? [] : setters.Select(setter => element.Attributes.FirstOrDefault(attribute => attribute.Name == setter.Property
                && Raw(document, attribute) == setter.Value)).ToArray();
            if (element is null || attributes.Any(attribute => attribute is null) || element.Attribute("Style") is not null)
                throw new RefactoringException($"{Path.GetFileName(occurrence.Path)} changed since the search. Search again.");
            return (Index: index, Document: document, Element: element, Attributes: attributes.OfType<XamlSyntax.Attribute>().ToArray());
        }).ToArray();
        var key = request.Key?.Trim() ?? "";
        int forced = 0;
        foreach (var (place, indexes) in NewResourceTargets(group, target, chosen, load))
        {
            if (ValidateKey(key, place) is { } problem) throw new RefactoringException(problem);
            var mine = elements.Where(element => indexes.Contains(element.Index)).ToArray();
            var namespaces = new Namespaces(place);
            namespaces.Require(mine[0].Element, [""]);
            var x = namespaces.For(Language, "x");
            var wpf = namespaces.For(Presentation, "wpf") is { Length: > 0 } prefix ? prefix + ":" : "";
            var markup = new StringBuilder($"<{wpf}Style {X(x)}Key=\"{key}\" TargetType=\"{type}\">");
            foreach (var (property, value) in setters)
                markup.Append($"\n{place.In.Unit}<{wpf}Setter Property=\"{property}\" Value=\"{value.Replace("\"", "&quot;", StringComparison.Ordinal)}\" />");
            markup.Append($"\n</{wpf}Style>");
            var uses = mine.Where(item => SamePath(item.Document.Path, place.In.Path)).Select(item => item.Element.NameStart).ToArray();
            var placement = PlaceEntry(place, markup.ToString(), uses);
            edits.Add(place.In.Path, place.In.Text, place.In.Input.Version, placement);
            namespaces.AddTo(edits);
            foreach (var item in mine)
            {
                bool later = SamePath(item.Document.Path, place.In.Path) && placement.Start >= item.Element.NameStart;
                bool dynamic = request.Dynamic || later;
                if (dynamic && !request.Dynamic) forced++;
                var reference = $"{{{(dynamic ? "DynamicResource" : "StaticResource")} {key}}}";
                // The Style attribute takes the place of the first attribute it replaces, keeping the tag's layout.
                var ordered = item.Attributes.OrderBy(attribute => attribute.NameStart).ToArray();
                edits.Add(item.Document.Path, item.Document.Text, item.Document.Input.Version,
                    new TextEdit(ordered[0].NameStart, ordered[0].ValueEnd + 1 - ordered[0].NameStart, $"Style=\"{reference}\""));
                foreach (var attribute in ordered.Skip(1)) edits.Add(item.Document.Path, item.Document.Text, item.Document.Input.Version, XamlInspections.Removal(item.Document.Text, attribute));
            }
        }
        if (forced > 0) warnings.Add($"{Plural(forced, "element")} {(forced == 1 ? "comes" : "come")} before the style is declared, so {(forced == 1 ? "it uses" : "they use")} DynamicResource.");
    }

    // ------------------------------------------------------------------ Use resource at the caret

    /// <summary>
    /// The resources of the caret literal's value that a StaticResource there would find, searched in WPF's order: each enclosing
    /// element's resources from the nearest (entries declared before the literal), then App.xaml's. In each dictionary its own entries come
    /// first, then its merged dictionaries from the last merged to the first, inline ones and files alike. The first resource of a key
    /// hides every later one, as it does at run time.
    /// </summary>
    public static IReadOnlyList<XamlResourceUse> UseResourceOffers(XamlRefactoringInput input, CancellationToken token = default) =>
        Read(input, token) is { } document ? UseResources(document) : [];

    private static List<XamlResourceUse> UseResources(Document document)
    {
        var uses = new List<XamlResourceUse>();
        if (document.Attribute is not { } attribute || XamlRepeatedValues.Literal(attribute) is not { } literal
            || XamlCleanupAnalyzer.InDictionaryEntry(attribute.Owner, XamlRepeatedValues.IsValueEntry)) return uses;
        var files = document.Input.Files ?? [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(document.Path) };
        void Consider(string text, Element dictionary, int before)
        {
            foreach (var entry in dictionary.Children)
            {
                if (IsPropertyElement(entry) || IsIgnored(entry) || entry.End > before || entry.Attribute(Language, "Key") is not { } keyAttribute) continue;
                if (!XamlResourceGraph.LiteralKey(keyAttribute.Value.Text, out var key) || !seen.Add(key)) continue;
                if (XamlRepeatedValues.ResourceValue(text, entry) is not { } value || value.Value != literal.Value || uses.Count >= 3) continue;
                bool fits = literal.Type switch
                {
                    ValueType.Brush => value.Type == ValueType.Brush,
                    ValueType.Color => value.Type == ValueType.Color,
                    _ => value.Type == literal.Type
                };
                if (fits) uses.Add(new(new XamlRefactoringOffer(Kinds.UseResourcePrefix + key, $"Use resource '{key}'"), literal.Kind, literal.Value, key));
            }
        }
        // One dictionary as WPF searches it. A Source names a file: one this file merges, one App.xaml merges, or one not known here.
        void Search(Document owner, Element dictionary, Func<Element, XamlResourceFile?> source, int before)
        {
            Consider(owner.Text, dictionary, before);
            var merged = dictionary.Children.Where(child => child.LocalName == "ResourceDictionary.MergedDictionaries")
                .SelectMany(property => property.Children).Where(child => !IsIgnored(child) && IsPresentation(child, "ResourceDictionary")).Reverse();
            foreach (var child in merged)
            {
                if (child.Start > before) continue;
                if (child.Attribute("Source") is null) Search(owner, child, source, before);
                else if (source(child) is { } file) SearchFile(file);
            }
        }
        void SearchFile(XamlResourceFile file)
        {
            if (!read.Add(Path.GetFullPath(file.Path)) || Read(new XamlRefactoringInput(file.Path, file.Text, file.Version, 0), document.Token) is not { } other) return;
            var dictionary = IsPresentation(other.Root, "ResourceDictionary") ? other.Root : ResourcesOf(other.Root) is { } resources ? Dictionary(resources) : null;
            // What that file merges in turn is not known here.
            if (dictionary is not null) Search(other, dictionary, _ => null, int.MaxValue);
        }
        // The element's own resources are read after its attributes, so they start from its parent.
        XamlResourceFile? MergedHere(Element element) => files.FirstOrDefault(file => !file.IsApplication && file.MergedAt == element.Start);
        for (var current = attribute.Owner.Parent; current is not null; current = current.Parent)
        {
            if (IsPropertyElement(current)) continue;
            var dictionary = current == document.Root && IsPresentation(current, "ResourceDictionary") ? current : ResourcesOf(current) is { } resources ? Dictionary(resources) : null;
            if (dictionary is not null) Search(document, dictionary, MergedHere, attribute.ValueStart);
        }
        XamlResourceFile? MergedByApplication(Element element) => files.FirstOrDefault(file => !file.IsApplication && file.MergedAt is null && file.SourceAt == element.Start);
        foreach (var application in files.Where(file => file.IsApplication))
        {
            if (!read.Add(Path.GetFullPath(application.Path)) || Read(new XamlRefactoringInput(application.Path, application.Text, application.Version, 0), document.Token) is not { } app) continue;
            if (ResourcesOf(app.Root) is { } resources) Search(app, Dictionary(resources), MergedByApplication, int.MaxValue);
        }
        // Dictionaries the application merges whose Source element is not known: the last merged is searched first.
        foreach (var file in files.Where(file => !file.IsApplication && file.MergedAt is null && file.SourceAt is null).Reverse()) SearchFile(file);
        return uses;
    }

    /// <summary>Replaces the literal at the caret with a StaticResource to the resource <paramref name="kind"/> names.</summary>
    public static XamlRefactoringResult ApplyUseResource(XamlRefactoringInput input, string kind, CancellationToken token = default)
    {
        if (Read(input, token) is not { } document) return Failed("The XAML is not well formed or is too large. Fix it and try again.");
        if (UseResources(document).FirstOrDefault(use => use.Offer.Kind == kind) is not { } use || document.Attribute is not { } attribute) return Failed(NotHere().Message);
        var edits = new EditSet(document);
        edits.Add(new TextEdit(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, $"{{StaticResource {use.Key}}}"));
        return edits.Result();
    }
}
