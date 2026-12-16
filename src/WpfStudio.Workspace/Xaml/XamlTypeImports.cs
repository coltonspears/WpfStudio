using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// For a type name in markup that resolves to nothing, finds the types with that name and offers to use each one through an
/// alias the document already has, or to declare the <c>xmlns</c> it needs.
/// </summary>
internal static class XamlTypeImports
{
    private const int MaximumCandidates = 6;

    /// <summary>A type name as written, and every place it has to change with.</summary>
    private sealed record TypeName(Element Element, string Name, IReadOnlyList<(int Start, int Length)> Places, bool IsElement);

    public static IReadOnlyList<XamlCodeAction> GetCodeActions(string path, string text, int position, long version, Compilation compilation, CancellationToken token = default)
    {
        // Markup with an undeclared alias is not well formed, and that is exactly what this mends.
        var elements = Read(text, token);
        if (elements.Count == 0 || Selected(elements, position) is not { } selected) return [];
        var resolver = new SchemaTypeResolver(compilation, token);
        if (resolver.Resolve(selected.Element, selected.Name) is not null) return [];
        var (typed, local) = SplitName(selected.Name);
        if (local.Length == 0) return [];
        var declared = Declared(selected.Element);
        var root = elements[0];
        var actions = new List<(int Rank, XamlCodeAction Action)>();
        foreach (var type in Candidates(compilation, local, selected.IsElement, token))
        {
            var known = declared.Where(alias => SymbolEqualityComparer.Default.Equals(resolver.Resolve(alias.Value, local), type)).Select(alias => alias.Key)
                .OrderBy(alias => alias.Length).FirstOrDefault();
            if (known is not null)
            {
                var name = known.Length == 0 ? local : $"{known}:{local}";
                actions.Add((0, Action($"Use {name}", path, text, version, Rename(selected, name))));
                continue;
            }
            var uri = resolver.NamespaceFor(type);
            var alias = Free(typed.Length > 0 && !declared.ContainsKey(typed) ? typed : Suggest(type, compilation), elements);
            actions.Add((1, Action($"Import {alias}:{local} from {Describe(type, compilation)}", path, text, version,
                [.. Rename(selected, $"{alias}:{local}"), Declaration(text, root, alias, uri)])));
        }
        return actions.OrderBy(action => action.Rank).Select(action => action.Action).ToArray();
    }

    // ------------------------------------------------------------------ What the caret is on

    private static TypeName? Selected(IReadOnlyList<Element> elements, int position)
    {
        foreach (var element in elements)
        {
            bool onStart = position >= element.NameStart && position <= element.NameStart + element.NameLength;
            bool onEnd = element.EndTagStart is { } end && position >= end + 2 && position <= end + 2 + element.NameLength;
            if ((onStart || onEnd) && !XamlSchemaService.IgnoredElement(element))
            {
                // <Card.Header> is a property of the type; its name changes along with <Card>.
                var owner = element.LocalName.Contains('.') ? element.Parent : element;
                if (owner is null || owner.LocalName.Contains('.') || !(ReferenceEquals(owner, element) || element.Name.StartsWith(owner.Name + ".", StringComparison.Ordinal))) return null;
                var places = new List<(int, int)>();
                foreach (var part in owner.Children.Where(child => child.Name.StartsWith(owner.Name + ".", StringComparison.Ordinal)).Prepend(owner))
                {
                    places.Add((part.NameStart, owner.NameLength));
                    if (part.EndTagStart is { } closing) places.Add((closing + 2, owner.NameLength));
                }
                return new(owner, owner.Name, places, IsElement: true);
            }
            foreach (var attribute in element.Attributes)
            {
                if (position < attribute.ValueStart || position > attribute.ValueEnd) continue;
                var value = attribute.Value;
                if (value.Text.TrimStart().StartsWith('{'))
                {
                    if (InExtension(element, value.Text, 0, value.PositionAt(position)) is not { } found) return null;
                    return new(element, found.Name, [value.Span(found.Start, found.Length)], IsElement: false);
                }
                if (SplitName(attribute.Name).Local is not "TargetType" || value.Text.Trim() is not { Length: > 0 } name || value.Text.Length != name.Length) return null;
                return new(element, name, [(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart)], IsElement: false);
            }
        }
        return null;
    }

    /// <summary>The type named by the <c>x:Type</c> or <c>x:Static</c> around a position, however deeply it is nested.</summary>
    private static (string Name, int Start, int Length)? InExtension(Element element, string text, int offset, int position)
    {
        if (ParseExtension(text) is not { } extension) return null;
        foreach (var argument in extension.Arguments)
        {
            int start = offset + argument.Start;
            if (position < start || position > start + argument.Length) continue;
            if (argument.Value.StartsWith('{')) return InExtension(element, argument.Value, start, position);
            bool type = IsExtension(element, extension, Language, "Type"), constant = IsExtension(element, extension, Language, "Static");
            if (!type && !constant || argument.Name is not (null or "TypeName" or "Member")) return null;
            // x:Static names a member; the type is what comes before its last dot.
            var name = constant ? argument.Value.LastIndexOf('.') is > 0 and var dot ? argument.Value[..dot] : "" : argument.Value;
            return name.Length == 0 || name.AsSpan().ContainsAny(" '\"") ? null : (name, start, name.Length);
        }
        return null;
    }

    // ------------------------------------------------------------------ Types

    private static IEnumerable<INamedTypeSymbol> Candidates(Compilation compilation, string name, bool element, CancellationToken token)
    {
        var found = new List<INamedTypeSymbol>();
        foreach (var assembly in new[] { compilation.Assembly }.Concat(compilation.SourceModule.ReferencedAssemblySymbols))
        {
            token.ThrowIfCancellationRequested();
            // The names an assembly declares are known without walking its namespaces, and almost none declares this one.
            if (!assembly.TypeNames.Contains(name)) continue;
            bool own = SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly);
            foreach (var type in Types(assembly.GlobalNamespace, name, token))
                if (type.Arity == 0 && (type.DeclaredAccessibility == Accessibility.Public || own && type.DeclaredAccessibility == Accessibility.Internal)
                    && (!element || type is { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false, IsStatic: false }))
                    found.Add(type);
            if (found.Count >= MaximumCandidates) break;
        }
        return found.Take(MaximumCandidates);
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var type in ns.GetTypeMembers(name)) yield return type;
        foreach (var child in ns.GetNamespaceMembers())
        foreach (var type in Types(child, name, token)) yield return type;
    }

    private static string Describe(INamedTypeSymbol type, Compilation compilation)
    {
        var ns = type.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : "the global namespace";
        return SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) ? ns : $"{ns} in {type.ContainingAssembly.Name}";
    }

    // ------------------------------------------------------------------ Aliases

    /// <summary>The aliases in scope at an element, nearest declaration first; the empty one is the default namespace.</summary>
    private static Dictionary<string, string> Declared(Element element)
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var current = element; current is not null; current = current.Parent)
            foreach (var attribute in current.Attributes)
                if (attribute.Name == "xmlns") declared.TryAdd("", attribute.Value.Text);
                else if (attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) declared.TryAdd(attribute.Name["xmlns:".Length..], attribute.Value.Text);
        return declared;
    }

    /// <summary>The project's root namespace is "local" by custom; any other goes by its last part.</summary>
    private static string Suggest(INamedTypeSymbol type, Compilation compilation)
    {
        if (type.ContainingNamespace is not { IsGlobalNamespace: false } ns) return "local";
        bool own = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
        return own && ns.ToDisplayString() == compilation.AssemblyName ? "local" : ns.Name.ToLowerInvariant();
    }

    private static string Free(string alias, IReadOnlyList<Element> elements)
    {
        var taken = elements.SelectMany(element => element.Attributes).Where(attribute => attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal))
            .Select(attribute => attribute.Name["xmlns:".Length..]).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(alias)) return alias;
        for (int number = 2; ; number++) if (!taken.Contains(alias + number)) return alias + number;
    }

    // ------------------------------------------------------------------ Edits

    private static IEnumerable<TextEdit> Rename(TypeName selected, string name) => selected.Places.Select(place => new TextEdit(place.Start, place.Length, name));

    /// <summary>Declares an alias after the root's other ones, on a line of its own when they have theirs.</summary>
    private static TextEdit Declaration(string text, Element root, string alias, string uri)
    {
        var declaration = $"xmlns:{alias}=\"{uri}\"";
        if (root.Attributes.LastOrDefault(attribute => attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) is not { } last)
            return new(root.NameStart + root.NameLength, 0, " " + declaration);
        int at = Math.Min(text.Length, last.ValueEnd + 1);
        if (IndentBefore(text, last.NameStart) is { } indent) return new(at, 0, NewLine(text) + indent + declaration);
        // The first alias often stands on the element's own line while the next ones are lined up under it.
        return new(at, 0, " " + declaration);
    }
}
