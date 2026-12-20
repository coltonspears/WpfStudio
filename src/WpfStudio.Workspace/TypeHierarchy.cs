using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

/// <summary>
/// What a type derives from and what derives from it, over one Roslyn snapshot, and what a member or type overrides, implements or
/// derives from (go to base). Base types and interfaces come from the type's own symbol, framework types included; derived types and
/// implementations are found in the solution's source only, up to <see cref="DerivedLimit"/>.
/// </summary>
internal static class TypeHierarchy
{
    /// <summary>
    /// How many derived types or implementations a hierarchy lists. A type such as a view model base in a large solution can have
    /// thousands; past this the tree is cut and says so. Settable for tests.
    /// </summary>
    internal static int DerivedLimit { get; set; } = 1000;

    /// <summary>A row of the hierarchy: <paramref name="Parent"/> is the index of the row it hangs under, -1 for a top row.</summary>
    internal sealed record Node(INamedTypeSymbol Type, TypeHierarchyRelation Relation, int Depth, int Parent, IReadOnlyList<ISymbol> Members);

    internal sealed record Hierarchy(INamedTypeSymbol Type, IReadOnlyList<Node> Nodes, bool Truncated);

    private static readonly SymbolDisplayFormat TypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <summary>The type a position is about: the type named there, the type of the member named there, or else the type the position is in.</summary>
    public static async Task<INamedTypeSymbol?> TypeAtAsync(Document document, int position, CancellationToken cancellationToken)
    {
        var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, cancellationToken).ConfigureAwait(false);
        if (symbol is not null)
        {
            symbol = await SymbolFinder.FindSourceDefinitionAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false) ?? symbol;
            if (TypeOf(symbol) is { } type) return type;
        }
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        for (var enclosing = model?.GetEnclosingSymbol(position, cancellationToken); enclosing is not null; enclosing = enclosing.ContainingSymbol)
            if (enclosing is INamedTypeSymbol named) return named.OriginalDefinition;
        return null;
    }

    private static INamedTypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        IAliasSymbol alias => TypeOf(alias.Target),
        INamedTypeSymbol { TypeKind: not TypeKind.Error } type => type.OriginalDefinition,
        IMethodSymbol or IPropertySymbol or IEventSymbol or IFieldSymbol => symbol.ContainingType?.OriginalDefinition,
        _ => null
    };

    /// <summary>
    /// The type of the XAML element the position is in (its start tag or its content): the x:Class type for an element that declares
    /// one, such as a window's root, otherwise the type the element's name resolves to. Property elements belong to their owner.
    /// </summary>
    public static INamedTypeSymbol? TypeAtXaml(string text, int position, Compilation compilation, CancellationToken cancellationToken)
    {
        XamlSyntax.Element? found = null;
        foreach (var element in XamlSyntax.Read(text, cancellationToken))
            if (position >= element.Start && position <= element.End && !element.LocalName.Contains('.') && (found is null || element.Start >= found.Start)) found = element;
        if (found is null || XamlSchemaService.IgnoredElement(found)) return null;
        if (found.Attribute(XamlSyntax.Language, "Class")?.Value.Text.Trim() is { Length: > 0 } declared
            && compilation.GetTypeByMetadataName(declared) is { TypeKind: not TypeKind.Error } own) return own;
        return new SchemaTypeResolver(compilation, cancellationToken).Resolve(found, found.Name)?.OriginalDefinition;
    }

    /// <summary>The type a documentation comment id names, from source when a project declares it, else from an assembly.</summary>
    public static async Task<INamedTypeSymbol?> FromIdAsync(Solution solution, string id, CancellationToken cancellationToken)
    {
        INamedTypeSymbol? fallback = null;
        foreach (var project in solution.Projects.Where(p => p.Language == LanguageNames.CSharp))
        {
            if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation) continue;
            if (DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not INamedTypeSymbol type) continue;
            if (type.Locations.Any(l => l.IsInSource)) return type.OriginalDefinition;
            fallback ??= type.OriginalDefinition;
        }
        return fallback;
    }

    public static string? IdOf(ISymbol symbol) => symbol.OriginalDefinition.GetDocumentationCommentId();

    public static string Display(INamedTypeSymbol type) => type.ToDisplayString(TypeFormat);

    /// <summary>A member as a row names it: its name, an explicit implementation with its interface, an indexer as this[].</summary>
    public static string DisplayMember(ISymbol member)
    {
        var explicitly = member switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations.FirstOrDefault<ISymbol>(),
            IPropertySymbol property => property.ExplicitInterfaceImplementations.FirstOrDefault(),
            IEventSymbol @event => @event.ExplicitInterfaceImplementations.FirstOrDefault(),
            _ => null
        };
        if (explicitly is not null) return explicitly.ContainingType.Name + "." + DisplayMember(explicitly);
        return member is IPropertySymbol { IsIndexer: true } ? "this[]" : member.Name;
    }

    public static string KindOf(INamedTypeSymbol type) => type.TypeKind switch
    {
        TypeKind.Class => type.IsRecord ? "record" : "class",
        TypeKind.Struct => type.IsRecord ? "record struct" : "struct",
        TypeKind.Interface => "interface",
        TypeKind.Enum => "enum",
        TypeKind.Delegate => "delegate",
        _ => "type"
    };

    /// <summary>
    /// The hierarchy of <paramref name="type"/>, in the order a tree shows it: the interfaces it implements (or, for an interface,
    /// extends), then its base classes from <c>object</c> down, the type itself, and the types derived from it or implementing it
    /// in the solution, each under its own base.
    /// </summary>
    public static async Task<Hierarchy> BuildAsync(INamedTypeSymbol type, Solution solution, CancellationToken cancellationToken)
    {
        type = type.OriginalDefinition;
        var nodes = new List<Node>();
        var own = OwnMembers(type);
        foreach (var contract in type.AllInterfaces.OrderBy(Display, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var implemented = type.TypeKind == TypeKind.Interface ? [] : Implementing(type, [contract]);
            nodes.Add(new(contract, TypeHierarchyRelation.Interface, 0, -1, implemented));
        }

        // Which of the type's members override a member declared at each base level; an override of an override counts at every level.
        var overridden = new Dictionary<INamedTypeSymbol, List<ISymbol>>(SymbolEqualityComparer.Default);
        foreach (var member in own)
            for (var original = Overridden(member); original is not null; original = Overridden(original))
            {
                var level = original.ContainingType.OriginalDefinition;
                if (!overridden.TryGetValue(level, out var list)) overridden[level] = list = [];
                if (!list.Contains(member, SymbolEqualityComparer.Default)) list.Add(member);
            }
        var chain = new List<INamedTypeSymbol>();
        for (var current = type.BaseType; current is not null && chain.Count < 64; current = current.BaseType) chain.Add(current);
        chain.Reverse();
        int parent = -1;
        for (var depth = 0; depth < chain.Count; depth++)
        {
            nodes.Add(new(chain[depth], TypeHierarchyRelation.Base, depth, parent, overridden.GetValueOrDefault(chain[depth].OriginalDefinition) ?? []));
            parent = nodes.Count - 1;
        }
        var self = nodes.Count;
        nodes.Add(new(type, TypeHierarchyRelation.Self, chain.Count, parent, []));

        var (derived, truncated) = await DerivedAsync(type, solution, cancellationToken).ConfigureAwait(false);
        var known = derived.ToHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var children = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
        foreach (var candidate in derived)
        {
            var above = ParentOf(candidate, type, known);
            if (!children.TryGetValue(above, out var list)) children[above] = list = [];
            list.Add(candidate);
        }
        var placed = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) { type };
        void Place(INamedTypeSymbol under, int index, int depth)
        {
            if (!children.TryGetValue(under, out var list)) return;
            foreach (var child in list.OrderBy(Display, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!placed.Add(child)) continue;
                nodes.Add(new(child, TypeHierarchyRelation.Derived, depth, index, MembersOver(child, type)));
                Place(child, nodes.Count - 1, depth + 1);
            }
        }
        Place(type, self, chain.Count + 1);
        return new(type, nodes, truncated);
    }

    private static async Task<(IReadOnlyList<INamedTypeSymbol> Types, bool Truncated)> DerivedAsync(INamedTypeSymbol type, Solution solution, CancellationToken cancellationToken)
    {
        // Every class derives from object, every struct from ValueType, every enum and delegate from theirs: listing them all would
        // be the whole solution. Framework interfaces such as IDisposable are special types too, and their implementations are wanted.
        if (type.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum
            or SpecialType.System_Delegate or SpecialType.System_MulticastDelegate) return ([], true);
        IEnumerable<INamedTypeSymbol> found = type.TypeKind switch
        {
            TypeKind.Interface => (await SymbolFinder.FindDerivedInterfacesAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false))
                .Concat(await SymbolFinder.FindImplementationsAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false)),
            TypeKind.Class => await SymbolFinder.FindDerivedClassesAsync(type, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false),
            _ => []
        };
        var all = found.Select(t => t.OriginalDefinition).Where(t => !SymbolEqualityComparer.Default.Equals(t, type)).ToArray();
        // The search finds framework types too (hundreds implement IDisposable), and the solution's own are what is asked for.
        // A framework type stays only when one of those derives from it, so that it keeps its place under its real base.
        var between = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declared in all.Where(InSource))
            for (var above = declared.BaseType?.OriginalDefinition; above is not null && !InSource(above); above = above.BaseType?.OriginalDefinition)
                if (IdOf(above) is { } id) between.Add(id);
        // A file compiled into several projects declares the type once in each: list it once. Two projects that each declare a
        // type of the same full name in a file of their own have two types, and both are listed.
        var distinct = all.Where(t => InSource(t) || (IdOf(t) is { } id && between.Contains(id)))
            .DistinctBy(DeclarationKey).OrderBy(Display, StringComparer.Ordinal).ToArray();
        var limit = Math.Max(1, DerivedLimit);
        return distinct.Length > limit ? (distinct[..limit], true) : (distinct, false);
    }

    private static bool InSource(INamedTypeSymbol type) => type.DeclaringSyntaxReferences.Length > 0;

    /// <summary>A type's id with the place of its source, which is the same in every project that compiles that source.</summary>
    private static string DeclarationKey(INamedTypeSymbol type)
    {
        var source = type.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree.FilePath + "@" + reference.Span.Start)
            .Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return (IdOf(type) ?? Display(type)) + "|" + (source ?? type.ContainingAssembly?.Identity.Name);
    }

    /// <summary>The row a derived type hangs under: its base class, else an interface it extends or implements directly, when that is in the tree.</summary>
    private static INamedTypeSymbol ParentOf(INamedTypeSymbol candidate, INamedTypeSymbol root, HashSet<INamedTypeSymbol> known)
    {
        if (candidate.BaseType?.OriginalDefinition is { } baseType && (known.Contains(baseType) || SymbolEqualityComparer.Default.Equals(baseType, root))) return baseType;
        foreach (var direct in candidate.Interfaces)
            if (known.Contains(direct.OriginalDefinition) && !SymbolEqualityComparer.Default.Equals(direct.OriginalDefinition, candidate)) return direct.OriginalDefinition;
        return root;
    }

    /// <summary>The members of a derived type that override a member of <paramref name="root"/>, or implement one when it is an interface.</summary>
    private static IReadOnlyList<ISymbol> MembersOver(INamedTypeSymbol derived, INamedTypeSymbol root)
    {
        if (root.TypeKind == TypeKind.Interface)
        {
            if (derived.TypeKind == TypeKind.Interface) return [];
            return Implementing(derived, derived.AllInterfaces.Where(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, root)));
        }
        return OwnMembers(derived).Where(member =>
        {
            for (var original = Overridden(member); original is not null; original = Overridden(original))
                if (SymbolEqualityComparer.Default.Equals(original.ContainingType.OriginalDefinition, root)) return true;
            return false;
        }).ToArray();
    }

    /// <summary>
    /// The members of <paramref name="type"/> that implement a member of the interfaces, directly or by overriding the member of a
    /// base class that implements it (an override of an abstract implementation runs as the interface member just the same).
    /// </summary>
    private static IReadOnlyList<ISymbol> Implementing(INamedTypeSymbol type, IEnumerable<INamedTypeSymbol> contracts)
    {
        var implementations = contracts.SelectMany(ContractMembers).Select(type.FindImplementationForInterfaceMember).OfType<ISymbol>()
            .Select(found => found.OriginalDefinition).ToHashSet<ISymbol>(SymbolEqualityComparer.Default);
        if (implementations.Count == 0) return [];
        return OwnMembers(type).Where(member =>
        {
            for (ISymbol? at = member; at is not null; at = Overridden(at))
                if (implementations.Contains(at.OriginalDefinition)) return true;
            return false;
        }).ToArray();
    }

    // A property's accessors are implemented with it: the property names them all.
    private static IEnumerable<ISymbol> ContractMembers(INamedTypeSymbol contract) =>
        contract.GetMembers().Where(member => member is not IMethodSymbol { AssociatedSymbol: not null });

    private static IReadOnlyList<ISymbol> OwnMembers(INamedTypeSymbol type) =>
        type.GetMembers().Where(member => !member.IsImplicitlyDeclared && member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } or IPropertySymbol or IEventSymbol).ToArray();

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null
    };

    /// <summary>
    /// What go to base starts from at a position: the type or member named there, or else the member or type the position is in.
    /// An accessor stands for its property or event, a lambda or local function for the member it is written in.
    /// </summary>
    public static async Task<ISymbol?> BaseSubjectAsync(Document document, int position, CancellationToken cancellationToken)
    {
        var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, cancellationToken).ConfigureAwait(false);
        if (symbol is not null)
        {
            symbol = await SymbolFinder.FindSourceDefinitionAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false) ?? symbol;
            if (Subject(symbol) is { } named) return named;
        }
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        for (var enclosing = model?.GetEnclosingSymbol(position, cancellationToken); enclosing is not null; enclosing = enclosing.ContainingSymbol)
            if (Subject(enclosing) is { } found) return found;
        return null;
    }

    private static ISymbol? Subject(ISymbol symbol) => symbol switch
    {
        IAliasSymbol alias => Subject(alias.Target),
        IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor => accessor.AssociatedSymbol!.OriginalDefinition,
        IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } or IPropertySymbol or IEventSymbol => symbol.OriginalDefinition,
        INamedTypeSymbol { TypeKind: not TypeKind.Error } type => type.OriginalDefinition,
        _ => null
    };

    /// <summary>
    /// What <paramref name="symbol"/> overrides, implements or derives from, nearest first: for a member, the member it overrides,
    /// then the interface members it implements; for a class, record or struct, its base type; for an interface, the interfaces it extends.
    /// </summary>
    public static IReadOnlyList<ISymbol> BasesOf(ISymbol symbol)
    {
        if (symbol is INamedTypeSymbol type)
            return type.TypeKind == TypeKind.Interface ? [.. type.Interfaces] : type.BaseType is { } baseType ? [baseType] : [];
        var bases = new List<ISymbol>();
        if (Overridden(symbol) is { } original) bases.Add(original);
        IEnumerable<ISymbol> explicitly = symbol switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations,
            IPropertySymbol property => property.ExplicitInterfaceImplementations,
            IEventSymbol @event => @event.ExplicitInterfaceImplementations,
            _ => []
        };
        bases.AddRange(explicitly);
        if (symbol.ContainingType is { TypeKind: not TypeKind.Interface } owner)
            foreach (var contract in owner.AllInterfaces)
            foreach (var member in contract.GetMembers(symbol.Name))
                if (SymbolEqualityComparer.Default.Equals(owner.FindImplementationForInterfaceMember(member)?.OriginalDefinition, symbol.OriginalDefinition))
                    bases.Add(member);
        return bases.Distinct(SymbolEqualityComparer.Default).ToArray();
    }

    /// <summary>A member or type as go to base names it: Type.Member, or the type.</summary>
    public static string DisplayTarget(ISymbol symbol) => symbol is INamedTypeSymbol type ? Display(type)
        : symbol.ContainingType is { } owner ? Display(owner) + "." + DisplayMember(symbol) : symbol.Name;

    /// <summary>
    /// The declaration a row leads to: authored code before generated code, so a partial view's row opens its .xaml.cs and not the
    /// file the build generates. Null for a type declared only in an assembly.
    /// </summary>
    public static Location? DeclarationOf(ISymbol symbol, Solution solution)
    {
        var sources = symbol.Locations.Where(location => location.IsInSource && location.SourceTree is not null)
            .OrderBy(location => location.SourceTree!.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(location => location.SourceSpan.Start).ToArray();
        return sources.FirstOrDefault(location => ToolkitMembers.IsAuthored(location) && solution.GetDocument(location.SourceTree) is not (null or SourceGeneratedDocument))
            ?? sources.FirstOrDefault();
    }
}

/// <summary>What the type hierarchy list shows of an answer: which rows a filter keeps, and how its parts are counted.</summary>
public static class TypeHierarchyRows
{
    /// <summary>
    /// The indexes of the rows to show for <paramref name="filter"/>: rows whose type or listed members contain it (case ignored),
    /// with the rows above them in the tree so each match is still seen in its place, and the type asked about always. All rows when
    /// the filter is blank.
    /// </summary>
    public static IReadOnlyList<int> Matching(IReadOnlyList<TypeHierarchyNode> nodes, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return Enumerable.Range(0, nodes.Count).ToArray();
        filter = filter.Trim();
        var keep = new bool[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Relation != TypeHierarchyRelation.Self && !node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !node.Members.Any(member => member.Contains(filter, StringComparison.OrdinalIgnoreCase))) continue;
            // Parents always come before their children, so the walk up ends; the bound guards against a malformed answer.
            for (int at = i, steps = 0; at >= 0 && at < nodes.Count && !keep[at] && steps <= nodes.Count; at = nodes[at].Parent, steps++) keep[at] = true;
        }
        return Enumerable.Range(0, nodes.Count).Where(i => keep[i]).ToArray();
    }

    /// <summary>"2 base types, 1 interface, 3 derived types": what the hierarchy holds besides the type asked about.</summary>
    public static string Summary(TypeHierarchyResult result)
    {
        int Count(TypeHierarchyRelation relation) => result.Nodes.Count(node => node.Relation == relation);
        bool contract = result.Nodes.Any(node => node.Relation == TypeHierarchyRelation.Self && node.Kind == "interface");
        var parts = new List<string>();
        void Add(int count, string one, string many)
        {
            if (count > 0) parts.Add(count == 1 ? $"1 {one}" : $"{count} {many}");
        }
        Add(Count(TypeHierarchyRelation.Base), "base type", "base types");
        Add(Count(TypeHierarchyRelation.Interface), contract ? "base interface" : "interface", contract ? "base interfaces" : "interfaces");
        Add(Count(TypeHierarchyRelation.Derived), contract ? "derived type or implementation" : "derived type", contract ? "derived types and implementations" : "derived types");
        var text = parts.Count == 0 ? "no base types, interfaces or derived types" : string.Join(", ", parts);
        return result.Truncated ? text + " (more derived types are not listed)" : text;
    }
}
