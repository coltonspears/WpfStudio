using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Xaml;

/// <summary>The rule a new resource key follows. The refactoring form checks it as the key is typed; the worker checks it again.</summary>
public static partial class XamlResourceKeys
{
    [GeneratedRegex(@"^[A-Za-z_][\w.\-]*$")]
    private static partial Regex KeyPattern();

    /// <summary>Why <paramref name="key"/> cannot name a new resource in the dictionary called <paramref name="label"/>, or null when it can.</summary>
    public static string? Problem(string? key, string label, IReadOnlyCollection<string> keys)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Type a key for the resource.";
        key = key.Trim();
        if (!KeyPattern().IsMatch(key)) return "A key starts with a letter and holds letters, digits, '_', '.' or '-'.";
        if (keys.Contains(key, StringComparer.Ordinal)) return $"{label} already has a resource '{key}'.";
        return null;
    }
}

/// <summary>Where a resource can go, and extracting a value or an element to a resource.</summary>
internal static partial class XamlRefactorings
{
    private const string SystemNamespace = "clr-namespace:System;assembly=mscorlib";
    private static readonly string[] SystemNamespaces = [SystemNamespace, "clr-namespace:System;assembly=System.Runtime", "clr-namespace:System;assembly=netstandard"];

    [GeneratedRegex(@"(?<![\w/.:#])([A-Za-z_][\w\-]*):(?=[A-Za-z_])")]
    private static partial Regex PrefixReference();

    [GeneratedRegex(@"^(#([0-9A-Fa-f]{3,4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})|[A-Za-z]+|sc#[0-9.,\s]+)$")]
    private static partial Regex ColorValue();

    [GeneratedRegex(@"^-?\d+(\.\d+)?([\s,]+-?\d+(\.\d+)?){0,3}$")]
    private static partial Regex NumberList();

    // ------------------------------------------------------------------ What a value is

    /// <summary>The resource a literal value becomes: the element that declares it, and whether that element is a System type.</summary>
    private sealed record ValueKind(string Name, string Element, bool IsSystem = false);

    private static readonly ValueKind Brush = new("Brush", "SolidColorBrush"), ColorKind = new("Color", "Color"), ThicknessKind = new("Thickness", "Thickness"),
        CornerRadiusKind = new("CornerRadius", "CornerRadius"), DoubleKind = new("Double", "Double", true), Int32Kind = new("Int32", "Int32", true),
        BooleanKind = new("Boolean", "Boolean", true), StringKind = new("String", "String", true), FontFamilyKind = new("FontFamily", "FontFamily"),
        FontWeightKind = new("FontWeight", "FontWeight"), FontStyleKind = new("FontStyle", "FontStyle"), FontStretchKind = new("FontStretch", "FontStretch"),
        GridLengthKind = new("GridLength", "GridLength");

    /// <summary>The usual WPF properties by name, for when the project's types are not known.</summary>
    private static readonly Dictionary<string, ValueKind> KnownProperties = new(StringComparer.Ordinal)
    {
        ["Background"] = Brush, ["Foreground"] = Brush, ["BorderBrush"] = Brush, ["Fill"] = Brush, ["Stroke"] = Brush, ["CaretBrush"] = Brush,
        ["SelectionBrush"] = Brush, ["OpacityMask"] = Brush, ["Color"] = ColorKind,
        ["Margin"] = ThicknessKind, ["Padding"] = ThicknessKind, ["BorderThickness"] = ThicknessKind, ["CornerRadius"] = CornerRadiusKind,
        ["FontSize"] = DoubleKind, ["Width"] = DoubleKind, ["Height"] = DoubleKind, ["MinWidth"] = DoubleKind, ["MinHeight"] = DoubleKind,
        ["MaxWidth"] = DoubleKind, ["MaxHeight"] = DoubleKind, ["Opacity"] = DoubleKind, ["StrokeThickness"] = DoubleKind, ["LineHeight"] = DoubleKind,
        ["FontFamily"] = FontFamilyKind, ["FontWeight"] = FontWeightKind, ["FontStyle"] = FontStyleKind, ["FontStretch"] = FontStretchKind,
        ["Text"] = StringKind, ["Content"] = StringKind, ["Header"] = StringKind, ["Title"] = StringKind, ["ToolTip"] = StringKind, ["Tag"] = StringKind,
        ["MaxLength"] = Int32Kind, ["IsEnabled"] = BooleanKind, ["Focusable"] = BooleanKind
    };

    private static ValueKind? KindOfType(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        if (type is null) return null;
        switch (type.SpecialType)
        {
            case SpecialType.System_Double:
                return DoubleKind;
            case SpecialType.System_Int32:
                return Int32Kind;
            case SpecialType.System_Boolean:
                return BooleanKind;
            case SpecialType.System_String or SpecialType.System_Object:
                return StringKind;
        }
        return (type.ContainingNamespace?.ToDisplayString() + "." + type.Name) switch
        {
            "System.Windows.Media.Brush" or "System.Windows.Media.SolidColorBrush" => Brush,
            "System.Windows.Media.Color" => ColorKind,
            "System.Windows.Thickness" => ThicknessKind,
            "System.Windows.CornerRadius" => CornerRadiusKind,
            "System.Windows.Media.FontFamily" => FontFamilyKind,
            "System.Windows.FontWeight" => FontWeightKind,
            "System.Windows.FontStyle" => FontStyleKind,
            "System.Windows.FontStretch" => FontStretchKind,
            "System.Windows.GridLength" => GridLengthKind,
            _ => null
        };
    }

    /// <summary>The property a literal sets: its own name, or for a Setter's Value, the Setter's Property.</summary>
    private static string? PropertyName(XamlSyntax.Attribute attribute)
    {
        if (attribute.Name == "Value" && IsPresentation(attribute.Owner, "Setter"))
            return attribute.Owner.Attribute("Property")?.Value.Text.Trim() is { Length: > 0 } property && !property.StartsWith('{') ? property.Split('.')[^1] : null;
        return IsAttached(attribute) || attribute.Name.Contains(':') ? null : attribute.Name;
    }

    /// <summary>The resource a literal attribute can become, or null when it is not a literal or its type has no resource spelling.</summary>
    private static ValueKind? LiteralKind(Document document, XamlSyntax.Attribute attribute)
    {
        if (IsDirective(attribute) || IsIgnored(attribute.Owner) || attribute.Name == "Name" || attribute.Name == "Property") return null;
        var value = attribute.Value.Text;
        if (value.Length == 0 || value.StartsWith('{') || PropertyName(attribute) is not { } property) return null;
        ValueKind? kind = null;
        bool setter = attribute.Name == "Value";
        if (!setter && document.Member(attribute.Owner, property) is { } member)
        {
            if (member.IsEvent) return null;
            kind = KindOfType(member.ValueType);
            if (kind is null) return null;
        }
        kind ??= KnownProperties.GetValueOrDefault(property);
        if (kind is null) return null;
        var trimmed = value.Trim();
        bool valid = kind.Name switch
        {
            "Brush" or "Color" => ColorValue().IsMatch(trimmed) && (!trimmed.All(char.IsLetter) || IsColorName(trimmed)),
            "Double" => double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            "Int32" => int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            "Boolean" => bool.TryParse(trimmed, out _),
            "Thickness" or "CornerRadius" => NumberList().IsMatch(trimmed),
            "GridLength" => trimmed is "Auto" or "*" || trimmed.TrimEnd('*').Length == 0 || double.TryParse(trimmed.TrimEnd('*'), NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            "FontWeight" or "FontStyle" or "FontStretch" => trimmed.All(char.IsLetter),
            _ => true
        };
        return valid ? kind : null;
    }

    /// <summary>WPF's named colours are the web colours and Transparent; the system colours of Windows Forms are not among them.</summary>
    private static bool IsColorName(string name) => System.Drawing.Color.FromName(name) is { IsKnownColor: true, IsSystemColor: false };

    // ------------------------------------------------------------------ Where a resource can go

    /// <summary>
    /// A dictionary a resource can be written to: an existing one (<see cref="Container"/>), or the Resources an element does not have
    /// yet (<see cref="Owner"/>). <see cref="In"/> is the file it is in, which may be this one.
    /// </summary>
    private sealed class ResourceTarget
    {
        public required string Id { get; init; }
        public required string Label { get; init; }
        public required Document In { get; init; }
        public Element? Container { get; init; }
        public Element? Owner { get; init; }
        public int? MergedAt { get; init; }
        public bool SameFile { get; init; }
        public Element Scope => Container ?? Owner!;
        public IReadOnlyList<string> Keys => field ??= KeysOf(Container is null ? null : Dictionary(Container));
    }

    /// <summary>The dictionary that holds entries: a Resources property's own ResourceDictionary when it has one.</summary>
    private static Element Dictionary(Element container) =>
        IsPropertyElement(container) && container.Children.Where(child => !IsIgnored(child)).ToArray() is [{ } only] && IsPresentation(only, "ResourceDictionary")
            && only.Attribute(Language, "Key") is null ? only : container;

    private static IReadOnlyList<string> KeysOf(Element? dictionary)
    {
        if (dictionary is null) return [];
        var keys = new List<string>();
        foreach (var entry in dictionary.Children.Where(child => !IsPropertyElement(child)))
        {
            if (entry.Attribute(Language, "Key") is { } key) keys.Add(key.Value.Text.Trim());
            else if (IsPresentation(entry, "Style") && entry.Attribute("TargetType") is { } type) keys.Add(ImplicitKey(type.Value.Text));
        }
        return keys;
    }

    /// <summary>How an implicit style's key is written in a target's keys: <c>{x:Type Button}</c>.</summary>
    internal static string ImplicitKey(string targetType)
    {
        var type = targetType.Trim();
        if (type.StartsWith('{') && type.EndsWith('}'))
        {
            var inner = type[1..^1].Trim();
            var space = inner.IndexOf(' ');
            type = space < 0 ? inner : inner[(space + 1)..].Trim();
            if (type.StartsWith("TypeName=", StringComparison.Ordinal)) type = type["TypeName=".Length..];
        }
        return "{x:Type " + type + "}";
    }

    /// <summary>Whether a dictionary can take one more entry as plain markup.</summary>
    private static bool Writable(Element container)
    {
        var dictionary = Dictionary(container);
        if (!container.IsClosed || container.HasSignificantText || dictionary.HasSignificantText) return false;
        if (dictionary.Attribute("Source") is not null || dictionary.Attribute(Language, "Class") is not null) return false;
        // A Resources property that holds a dictionary and other entries beside it is not plain markup to add to.
        return dictionary == container || container.Children.Count(child => !IsIgnored(child)) == 1;
    }

    private static Element? ResourcesOf(Element element) =>
        element.Children.FirstOrDefault(child => child.Name == element.Name + ".Resources");

    private static readonly HashSet<string> WithoutResources = new(StringComparer.Ordinal)
    {
        "Setter", "EventSetter", "Trigger", "DataTrigger", "MultiTrigger", "MultiDataTrigger", "Condition", "RowDefinition", "ColumnDefinition",
        "Run", "LineBreak", "GradientStop", "SolidColorBrush", "LinearGradientBrush", "RadialGradientBrush", "Binding", "MultiBinding", "ResourceDictionary"
    };

    /// <summary>The dictionaries this file can reach, nearest first: the element's own, the root's, the application's and the merged ones.</summary>
    private static List<ResourceTarget> Targets(Document document, Element? element)
    {
        var targets = new List<ResourceTarget>();
        var root = document.Root;
        if (element is not null && element != root && !IsPropertyElement(element) && !IsIgnored(element) && element.Attribute("Resources") is null)
        {
            bool hasResources = document.Input.Compilation is not null
                ? document.TypeOf(element) is { } type && SchemaMembers.Find(type, "Resources") is not null
                : !WithoutResources.Contains(element.LocalName);
            var own = ResourcesOf(element);
            if (hasResources && (own is null || Writable(own)))
                targets.Add(new ResourceTarget { Id = "element", Label = $"This {element.LocalName}'s resources", In = document, Container = own, Owner = own is null ? element : null, SameFile = true });
        }
        if (IsPresentation(root, "ResourceDictionary"))
        {
            if (Writable(root)) targets.Add(new ResourceTarget { Id = "root", Label = "This dictionary", In = document, Container = root, SameFile = true });
        }
        else if (root.Attribute("Resources") is null && ResourcesOf(root) is var resources && (resources is null || Writable(resources)))
            targets.Add(new ResourceTarget { Id = "root", Label = $"{root.LocalName}.Resources in this file", In = document, Container = resources, Owner = resources is null ? root : null, SameFile = true });
        foreach (var file in document.Input.Files ?? [])
        {
            if (string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(document.Path), StringComparison.OrdinalIgnoreCase)) continue;
            if (Read(new XamlRefactoringInput(file.Path, file.Text, file.Version, 0), document.Token) is not { } other) continue;
            if (file.IsApplication)
            {
                if (!IsPresentation(other.Root, "Application") || other.Root.Attribute("Resources") is not null) continue;
                var appResources = ResourcesOf(other.Root);
                if (appResources is not null && !Writable(appResources)) continue;
                targets.Add(new ResourceTarget { Id = "app", Label = $"{Path.GetFileName(file.Path)} (the whole application)", In = other, Container = appResources, Owner = appResources is null ? other.Root : null });
            }
            else if (IsPresentation(other.Root, "ResourceDictionary") && Writable(other.Root))
                targets.Add(new ResourceTarget { Id = "file:" + file.Path, Label = file.Label, In = other, Container = other.Root, MergedAt = file.MergedAt });
        }
        return targets;
    }

    /// <summary>
    /// Where an entry goes in a target: before the first entry that uses it, so that a StaticResource never looks ahead, otherwise last.
    /// Returns the edit and the offset the entry is declared at.
    /// </summary>
    private static TextEdit PlaceEntry(ResourceTarget target, string entry, IReadOnlyList<int> uses)
    {
        var document = target.In;
        entry = entry.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (target.Container is null)
        {
            var name = target.Owner!.Name + ".Resources";
            return InsertFirstChild(document, target.Owner, $"<{name}>\n{document.Unit}{entry.Replace("\n", "\n" + document.Unit, StringComparison.Ordinal)}\n</{name}>");
        }
        var dictionary = Dictionary(target.Container);
        var entries = dictionary.Children.Where(child => !IsPropertyElement(child)).ToArray();
        if (target.SameFile && entries.FirstOrDefault(item => uses.Any(use => use >= item.Start && use < item.End)) is { } user)
        {
            if (document.Indent(user) is { } indent) return new(user.Start - indent.Length, 0, indent + Place(document, entry, indent) + document.NewLine);
            return new(user.Start, 0, Place(document, entry, ""));
        }
        if (dictionary.Children.Count > 0)
        {
            var last = dictionary.Children[^1];
            var indent = document.Indent(last) ?? (document.Indent(dictionary) ?? "") + document.Unit;
            return new(last.End, 0, document.NewLine + indent + Place(document, entry, indent));
        }
        return InsertFirstChild(document, dictionary, entry);
    }

    /// <summary>Whether a StaticResource at <paramref name="use"/> in this file finds an entry placed by <paramref name="placement"/>.</summary>
    private static bool FindsStatically(ResourceTarget target, TextEdit placement, int use) =>
        target.SameFile ? placement.Start < use : target.MergedAt is not { } merged || merged < use;

    private static string ForwardReason(ResourceTarget target, Element user) =>
        target.SameFile && (target.Owner == user || target.Container?.Parent == user)
            ? $"The {user.LocalName}'s own resources are read after its attributes, so a StaticResource would not find this one yet. DynamicResource looks it up when it is used."
            : "The resource would be declared after this use, so a StaticResource would not find it yet. DynamicResource looks it up when it is used.";

    // ------------------------------------------------------------------ Namespaces in the target

    /// <summary>The namespace declarations an insertion needs in its file, and the prefixes it writes.</summary>
    private sealed class Namespaces(ResourceTarget target)
    {
        private readonly Dictionary<string, string> _added = new(StringComparer.Ordinal);

        /// <summary>The prefix the target uses for <paramref name="uri"/>, declaring <paramref name="preferred"/> when it has none. Empty for the default namespace.</summary>
        public string For(string uri, string preferred, params string[] alternatives)
        {
            var scope = target.Scope;
            if (scope.LookupNamespace("") == uri) return "";
            foreach (var attribute in Ancestors(scope).SelectMany(element => element.Attributes))
                if (attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) && (attribute.Value.Text == uri || alternatives.Contains(attribute.Value.Text))
                    && scope.LookupNamespace(attribute.Name[6..]) == attribute.Value.Text) return attribute.Name[6..];
            foreach (var (prefix, value) in _added) if (value == uri) return prefix;
            var chosen = preferred;
            for (int number = 2; scope.LookupNamespace(chosen) is not null || _added.ContainsKey(chosen); number++) chosen = preferred + number;
            _added[chosen] = uri;
            return chosen;
        }

        /// <summary>Requires the prefixes moved markup uses to mean in the target what they meant where it came from.</summary>
        public void Require(Element from, IEnumerable<string> prefixes)
        {
            foreach (var prefix in prefixes.Distinct(StringComparer.Ordinal))
            {
                var uri = from.LookupNamespace(prefix);
                if (uri is null) continue;
                var there = target.Scope.LookupNamespace(prefix) ?? _added.GetValueOrDefault(prefix);
                if (there == uri) continue;
                var file = Path.GetFileName(target.In.Path);
                if (prefix.Length == 0) throw new RefactoringException($"{file} uses another default namespace. Choose another place for this resource.");
                if (there is not null) throw new RefactoringException($"The prefix '{prefix}' means another namespace in {file}. Declare it the same way there first, or choose another place.");
                _added[prefix] = uri;
            }
        }

        public void AddTo(EditSet edits)
        {
            if (_added.Count == 0) return;
            var document = target.In;
            var declarations = string.Join(" ", _added.Select(pair => $"xmlns:{pair.Key}=\"{EscapeAttribute(pair.Value)}\""));
            var root = document.Root;
            var last = root.Attributes.LastOrDefault(attribute => attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) ?? root.Attributes.LastOrDefault();
            TextEdit edit;
            if (last is null) edit = new(root.NameStart + root.NameLength, 0, " " + declarations);
            else
            {
                int before = last.NameStart;
                while (before > 0 && char.IsWhiteSpace(document.Text[before - 1])) before--;
                var leading = document.Text[before..last.NameStart];
                edit = new(last.ValueEnd + 1, 0, (leading.Contains('\n') ? leading : " ") + declarations);
            }
            edits.Add(document.Path, document.Text, document.Input.Version, edit);
        }

        private static IEnumerable<Element> Ancestors(Element element)
        {
            for (var current = element; current is not null; current = current.Parent) yield return current;
        }
    }

    /// <summary>The prefixes a piece of markup uses in names and values, apart from those it declares itself.</summary>
    private static IEnumerable<string> PrefixesUsed(Element element, IEnumerable<XamlSyntax.Attribute>? only = null)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var used = new List<string>();
        void Visit(Element current, IEnumerable<XamlSyntax.Attribute> attributes)
        {
            used.Add(Prefix(current.Name));
            foreach (var attribute in attributes)
            {
                if (attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal))
                {
                    declared.Add(attribute.Name[6..]);
                    continue;
                }
                if (attribute.Name == "xmlns")
                {
                    declared.Add("");
                    continue;
                }
                used.Add(Prefix(attribute.Name));
                foreach (Match match in PrefixReference().Matches(attribute.Value.Text)) used.Add(match.Groups[1].Value);
            }
        }
        if (only is not null)
        {
            foreach (var attribute in only)
            {
                used.Add(Prefix(attribute.Name));
                foreach (Match match in PrefixReference().Matches(attribute.Value.Text)) used.Add(match.Groups[1].Value);
            }
        }
        else
        {
            var stack = new Stack<Element>([element]);
            while (stack.TryPop(out var current))
            {
                Visit(current, current.Attributes);
                foreach (var child in current.Children) stack.Push(child);
            }
        }
        return used.Where(prefix => !declared.Contains(prefix) && prefix is not ("xml" or "xmlns"));
    }

    /// <summary>Properties whose value can be a path that WPF resolves against the file it is written in.</summary>
    private static readonly HashSet<string> PathProperties = new(StringComparer.Ordinal) { "FontFamily", "Source", "ImageSource", "UriSource", "NavigateUri", "Icon" };

    /// <summary>
    /// A value that names a file relative to the markup it is written in, such as "Images/logo.png" or "../Fonts/#Inter". One that starts
    /// with "/" is rooted in the application and one with a scheme is absolute; both mean the same from any file.
    /// </summary>
    private static bool IsRelativePath(string property, string value)
    {
        var text = value.Trim();
        if (!PathProperties.Contains(property) || text.Length == 0 || text.StartsWith('{') || text.StartsWith('/') || text.Contains("://", StringComparison.Ordinal)) return false;
        return property != "FontFamily" || text.Contains('#') || text.Contains('/') || text.Contains('\\');
    }

    /// <summary>Whether a dictionary is in another folder than this file, where a relative path would point elsewhere.</summary>
    private static bool InAnotherFolder(Document document, ResourceTarget target) =>
        !string.Equals(Path.GetDirectoryName(Path.GetFullPath(target.In.Path)), Path.GetDirectoryName(Path.GetFullPath(document.Path)), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether what extract to resource would move holds a relative path: the attribute's value, or any attribute in the moved element.</summary>
    private static bool HoldsRelativePath(ResourceSite site)
    {
        if (site.Attribute is { } attribute) return IsRelativePath(site.Property, attribute.Value.Text);
        var subtree = new Stack<Element>([site.Value!]);
        while (subtree.TryPop(out var current))
        {
            if (current.Attributes.Any(item => IsRelativePath(item.Name, item.Value.Text))) return true;
            foreach (var child in current.Children) subtree.Push(child);
        }
        return false;
    }

    /// <summary>The dictionaries the site's value can go to: not one in another folder when the value is a relative path.</summary>
    private static List<ResourceTarget> ResourceTargets(Document document, ResourceSite site)
    {
        var targets = Targets(document, site.User);
        if (HoldsRelativePath(site)) targets.RemoveAll(target => InAnotherFolder(document, target));
        return targets;
    }

    private static string UniqueKey(string preferred, IReadOnlyList<string> keys)
    {
        var key = preferred;
        for (int number = 2; keys.Contains(key, StringComparer.Ordinal); number++) key = preferred + number;
        return key;
    }

    private static string? ValidateKey(string? key, ResourceTarget target) => XamlResourceKeys.Problem(key, target.Label, target.Keys);

    private static XamlResourceTarget Describe(ResourceTarget target, int otherUses, string? dynamicReason) =>
        new(target.Id, target.Label, target.Keys, otherUses, dynamicReason);

    private static ResourceTarget Chosen(List<ResourceTarget> targets, string? id) =>
        targets.FirstOrDefault(target => target.Id == id) ?? throw new RefactoringException("Choose where the resource goes.");

    // ------------------------------------------------------------------ Extract to resource

    /// <summary>What extract to resource works on: a literal attribute, or an element that is the whole value of a property element.</summary>
    private sealed record ResourceSite(XamlSyntax.Attribute? Attribute, ValueKind? Kind, Element? Value, Element User, string Property);

    private static ResourceSite? ResourceSiteAt(Document document)
    {
        // A brush keeps its value as an attribute; every other kind becomes element text, which must read the same.
        if (document.Attribute is { } attribute && LiteralKind(document, attribute) is { } kind)
            return kind != Brush && AsElementText(document, attribute) is null ? null : new(attribute, kind, null, attribute.Owner, PropertyName(attribute)!);
        // An element written out under a property element, such as a gradient under Background.
        if (document is not { Element: { } value, OnTag: true } || IsPropertyElement(value) || IsIgnored(value) || value.Parent is not { } property
            || !IsPropertyElement(property) || property.Parent is not { } owner || property.HasSignificantText || property.Attributes.Count > 0) return null;
        // The property element goes; a comment beside the value would go with it.
        if (property.Children.Count(child => !IsIgnored(child)) != 1 || !value.IsClosed || !NothingBesideChildren(document, property)) return null;
        var (prefix, local) = SplitName(property.Name);
        var parts = local.Split('.');
        if (parts.Length != 2 || parts[1] is "Resources" or "MergedDictionaries" or "Triggers" or "RowDefinitions" or "ColumnDefinitions" or "Children" or "Items" or "Columns") return null;
        if (ExtensionElements.ContainsKey(value.LocalName) || value.LocalName is "MultiBinding" or "PriorityBinding" or "Null" or "TemplateBinding" or "RelativeSource") return null;
        // A resource is shared; names inside it would clash, and a key on it already makes it one.
        var subtree = new Stack<Element>([value]);
        while (subtree.TryPop(out var current))
        {
            if (current.Attribute(Language, "Name") is not null || current.Attribute("Name") is not null || current.Attribute(Language, "Key") is not null) return null;
            foreach (var child in current.Children) subtree.Push(child);
        }
        var ownerName = (prefix.Length > 0 ? prefix + ":" : "") + parts[0];
        var attributeName = ownerName == owner.Name ? parts[1] : property.Name;
        if (owner.Attribute(attributeName) is not null) return null;
        return new(null, null, value, owner, attributeName);
    }

    /// <summary>The other attributes with the same literal value and kind, within the element when the target is its own resources.</summary>
    private static IReadOnlyList<XamlSyntax.Attribute> IdenticalValues(Document document, ResourceSite site, Element? within)
    {
        if (site.Attribute is not { } original) return [];
        var raw = Raw(document, original);
        return document.Elements.Where(element => within is null || element.Start >= within.Start && element.End <= within.End)
            .SelectMany(element => element.Attributes)
            .Where(attribute => attribute != original && Raw(document, attribute) == raw && LiteralKind(document, attribute) is { } kind && kind.Name == site.Kind!.Name)
            .ToArray();
    }

    private static string SuggestKey(ResourceSite site, Document document)
    {
        string owner = site.User.LocalName is "Setter" ? "" : site.User.LocalName;
        if (site.Attribute is { } attribute)
        {
            var value = attribute.Value.Text.Trim();
            if (site.Kind == Brush && value.All(char.IsLetter)) return value + "Brush";
            return owner + site.Property + (site.Kind == Brush && !site.Property.EndsWith("Brush", StringComparison.Ordinal) ? "Brush" : "");
        }
        return owner + site.Property + (site.Value!.LocalName.EndsWith("Brush", StringComparison.Ordinal) && !site.Property.EndsWith("Brush", StringComparison.Ordinal) ? "Brush" : "");
    }

    private static int UseOffset(ResourceSite site) => site.Attribute?.ValueStart ?? site.User.NameStart;

    private static XamlRefactoringOffer? OfferExtractResource(Document document)
    {
        if (ResourceSiteAt(document) is not { } site) return null;
        var targets = ResourceTargets(document, site);
        if (targets.Count == 0) return null;
        var described = targets.Select(target =>
        {
            var placement = PlaceEntry(target, "<Probe />", [UseOffset(site)]);
            var others = IdenticalValues(document, site, target.Id == "element" ? site.User : null).Count;
            return Describe(target, others, FindsStatically(target, placement, UseOffset(site)) ? null : ForwardReason(target, site.User));
        }).ToArray();
        var defaultTarget = targets.FirstOrDefault(target => target.Id == "root") ?? targets[0];
        var title = site.Attribute is { } attribute ? $"Extract {attribute.Name} value to a resource…" : $"Extract {site.Value!.LocalName} to a resource…";
        return new(Kinds.ExtractResource, title, new XamlRefactoringForm(SuggestedKey: UniqueKey(SuggestKey(site, document), defaultTarget.Keys), Targets: described));
    }

    private static XamlRefactoringResult ApplyExtractResource(Document document, XamlRefactoringChoices choices)
    {
        if (ResourceSiteAt(document) is not { } site) throw NotHere();
        var target = Chosen(ResourceTargets(document, site), choices.Target);
        if (ValidateKey(choices.Key, target) is { } problem) throw new RefactoringException(problem);
        var key = choices.Key!.Trim();
        var edits = new EditSet(document);
        var namespaces = new Namespaces(target);
        var x = namespaces.For(Language, "x");
        string entry;
        IReadOnlyList<int> uses;
        IReadOnlyList<XamlSyntax.Attribute> replaced = [];
        if (site.Attribute is { } attribute)
        {
            replaced = [attribute, .. choices.ReplaceAll ? IdenticalValues(document, site, target.Id == "element" ? site.User : null) : []];
            uses = replaced.Select(item => item.ValueStart).ToArray();
            var kind = site.Kind!;
            var element = kind.IsSystem ? namespaces.For(SystemNamespace, "sys", SystemNamespaces) + ":" + kind.Element
                : (namespaces.For(Presentation, "wpf") is { Length: > 0 } wpf ? wpf + ":" : "") + kind.Element;
            var raw = Raw(document, attribute);
            entry = kind == Brush
                ? $"<{element} {X(x)}Key=\"{key}\" Color=\"{raw.Replace("\"", "&quot;", StringComparison.Ordinal)}\" />"
                : $"<{element} {X(x)}Key=\"{key}\">{AsElementText(document, attribute)}</{element}>";
        }
        else
        {
            var value = site.Value!;
            namespaces.Require(value, PrefixesUsed(value));
            uses = [UseOffset(site)];
            var text = ApplyWithin(document.Text, value.Start, value.End, [new TextEdit(value.NameStart + value.NameLength, 0, $" {X(x)}Key=\"{key}\"")]);
            entry = Reindent(text.Replace("\r\n", "\n", StringComparison.Ordinal), document.Indent(value) ?? "", "");
        }
        var placement = PlaceEntry(target, entry, uses);
        edits.Add(target.In.Path, target.In.Text, target.In.Input.Version, placement);
        namespaces.AddTo(edits);
        int forced = 0;
        string Reference(int use)
        {
            bool dynamic = choices.Dynamic || !FindsStatically(target, placement, use);
            if (dynamic && !choices.Dynamic) forced++;
            return $"{{{(dynamic ? "DynamicResource" : "StaticResource")} {key}}}";
        }
        if (site.Attribute is not null)
            foreach (var item in replaced) edits.Add(new TextEdit(item.ValueStart, item.ValueEnd - item.ValueStart, Reference(item.ValueStart)));
        else
        {
            var property = site.Value!.Parent!;
            edits.Add(AddAttribute(document, site.User, $"{site.Property}=\"{Reference(UseOffset(site))}\""));
            edits.Add(XamlInspections.Removal(document.Text, property.Start, property.End));
        }
        if (forced > 0) edits.Warnings.Add($"{forced} use{(forced == 1 ? " comes" : "s come")} before the resource is declared, so {(forced == 1 ? "it uses" : "they use")} DynamicResource.");
        if (document.Root.LookupNamespace("") is not (null or Presentation)) edits.Warnings.Add("This file's default namespace is not WPF's; check the StaticResource and DynamicResource references.");
        return edits.Result();
    }

    private static string X(string prefix) => prefix.Length == 0 ? "" : prefix + ":";
}
