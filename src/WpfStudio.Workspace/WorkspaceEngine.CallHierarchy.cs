using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    public Task<CallHierarchyResult> FindCallersAsync(CallHierarchyRequest request, CancellationToken cancellationToken) =>
        AnswerCallsAsync(request, CallHierarchy.FindCallersAsync, outgoing: false, cancellationToken);

    public Task<CallHierarchyResult> FindCallsFromAsync(CallHierarchyRequest request, CancellationToken cancellationToken) =>
        AnswerCallsAsync(request, CallHierarchy.FindCallsFromAsync, outgoing: true, cancellationToken);

    private async Task<CallHierarchyResult> AnswerCallsAsync(CallHierarchyRequest request,
        Func<ISymbol, Solution, CancellationToken, Task<IReadOnlyList<CallHierarchy.Call>>> find, bool outgoing, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        ISymbol? member;
        Solution solution;
        if (request.SymbolId is { Length: > 0 } id)
        {
            lock (_gate) solution = RequireSolution();
            member = await CallHierarchy.FromIdAsync(solution, id, cancellationToken).ConfigureAwait(false);
            if (member is null) return new("", id, [], "That member is no longer in the workspace.");
        }
        else
        {
            var document = await GetNavigationDocumentAsync(request.Path, request.Version, cancellationToken).ConfigureAwait(false);
            solution = document.Project.Solution;
            member = await CallHierarchy.MemberAtAsync(document, request.Position, cancellationToken).ConfigureAwait(false);
            if (member is null) return new("", null, [], "Put the caret on a method, property, constructor or event, or inside one.");
        }
        var calls = await find(member, solution, cancellationToken).ConfigureAwait(false);
        var sites = new List<CallSite>(calls.Count);
        foreach (var call in calls)
        {
            var location = await ToLocationAsync(call.Location, CallHierarchy.Display(call.Member), cancellationToken).ConfigureAwait(false);
            if (call.Location.SourceTree is { } tree && solution.GetDocument(tree)?.Project is { } project)
                location = location with { ProjectPath = project.FilePath, ProjectName = project.Name };
            sites.Add(new(location, CallHierarchy.Display(call.Member), CallHierarchy.IdOf(call.Member), call.Through is null ? null : CallHierarchy.Display(call.Through)));
        }
        var status = outgoing && sites.Count == 0 && !member.Locations.Any(l => l.IsInSource)
            ? CallHierarchy.Display(member) + " is not in the workspace's source, so what it calls is not known." : null;
        return new(CallHierarchy.Display(member), CallHierarchy.IdOf(member),
            sites.DistinctBy(s => (s.Location.Path.ToUpperInvariant(), s.Location.Start)).ToArray(), status);
    }
}

/// <summary>
/// Calls to a member and calls a member makes, over one Roslyn snapshot. Calls to a member include calls through the interface
/// members and base members it implements or overrides, and, for an interface, abstract or virtual member, calls straight to its
/// implementations and overrides, since all of them can run it.
/// </summary>
internal static class CallHierarchy
{
    /// <summary>A call at <paramref name="Location"/>: <paramref name="Member"/> is the member the call is in (callers) or the member called (calls from).</summary>
    internal sealed record Call(Location Location, ISymbol Member, ISymbol? Through);

    private static readonly SymbolDisplayFormat MemberFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

    /// <summary>The member at <paramref name="position"/>: the one named there, or else the one the position is inside.</summary>
    public static async Task<ISymbol?> MemberAtAsync(Document document, int position, CancellationToken cancellationToken)
    {
        var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, cancellationToken).ConfigureAwait(false);
        if (symbol is not null)
        {
            symbol = await SymbolFinder.FindSourceDefinitionAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false) ?? symbol;
            if (Normalize(symbol) is { } named) return named;
        }
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        return model is null ? null : Normalize(model.GetEnclosingSymbol(position, cancellationToken));
    }

    /// <summary>The source member a documentation comment id names, in whichever project declares it.</summary>
    public static async Task<ISymbol?> FromIdAsync(Solution solution, string id, CancellationToken cancellationToken)
    {
        ISymbol? fallback = null;
        foreach (var project in solution.Projects.Where(p => p.Language == LanguageNames.CSharp))
        {
            if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation) continue;
            foreach (var symbol in DocumentationCommentId.GetSymbolsForDeclarationId(id, compilation))
            {
                if (Normalize(symbol) is not { } member) continue;
                if (member.Locations.Any(l => l.IsInSource)) return member;
                fallback ??= member;
            }
        }
        return fallback;
    }

    public static string? IdOf(ISymbol symbol) => symbol.OriginalDefinition.GetDocumentationCommentId();

    public static string Display(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } constructor => "new " + constructor.ContainingType.ToDisplayString(MemberFormat),
        IPropertySymbol { IsIndexer: true } indexer => indexer.ContainingType.ToDisplayString(MemberFormat) + "[]",
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } local when local.ContainingSymbol is { } owner => Display(owner) + "." + local.Name,
        _ => symbol.ToDisplayString(MemberFormat)
    };

    public static async Task<IReadOnlyList<Call>> FindCallersAsync(ISymbol member, Solution solution, CancellationToken cancellationToken)
    {
        member = member.OriginalDefinition;
        // An interface, abstract or virtual member runs as its implementations and overrides: calls written against those count too.
        var targets = new List<ISymbol> { member };
        // FindImplementationsAsync on a member leaves out abstract implementations and the overrides of them, so ask each implementing
        // type. The types come from the solution's compilations, so the member is looked up again in each one's own interface list.
        if (member.ContainingType is { TypeKind: TypeKind.Interface } contract && IdOf(member) is { } memberId)
        {
            var contractId = IdOf(contract);
            foreach (var type in await SymbolFinder.FindImplementationsAsync(contract, solution, transitive: true, cancellationToken: cancellationToken).ConfigureAwait(false))
            foreach (var own in type.AllInterfaces.Where(i => IdOf(i) == contractId).SelectMany(i => i.GetMembers(member.Name)).Where(m => IdOf(m) == memberId))
                if (type.FindImplementationForInterfaceMember(own) is { } implementation && !targets.Contains(implementation.OriginalDefinition, SymbolEqualityComparer.Default))
                    targets.Add(implementation.OriginalDefinition);
        }
        for (var i = 0; i < targets.Count; i++)
            if (targets[i].IsAbstract || targets[i].IsVirtual || targets[i].IsOverride)
                foreach (var found in await SymbolFinder.FindOverridesAsync(targets[i], solution, cancellationToken: cancellationToken).ConfigureAwait(false))
                    if (!targets.Contains(found, SymbolEqualityComparer.Default)) targets.Add(found);

        var calls = new Dictionary<(string?, int), Call>();
        foreach (var target in targets)
        foreach (var caller in await SymbolFinder.FindCallersAsync(target, solution, cancellationToken).ConfigureAwait(false))
        {
            var through = SymbolEqualityComparer.Default.Equals(caller.CalledSymbol.OriginalDefinition, member) ? null : caller.CalledSymbol.OriginalDefinition;
            var owner = Normalize(caller.CallingSymbol) ?? caller.CallingSymbol;
            foreach (var location in caller.Locations.Where(l => l.IsInSource))
                calls.TryAdd((location.SourceTree?.FilePath, location.SourceSpan.Start), new(location, owner, through));
        }
        return Ordered(calls.Values);
    }

    public static async Task<IReadOnlyList<Call>> FindCallsFromAsync(ISymbol member, Solution solution, CancellationToken cancellationToken)
    {
        var calls = new Dictionary<(string?, int), Call>();
        foreach (var reference in member.OriginalDefinition.DeclaringSyntaxReferences)
        {
            var node = await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false);
            if (solution.GetDocument(node.SyntaxTree) is not { } document) continue;
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (model is null) continue;
            // A property's declaration holds its accessors; a field-like event or an auto-property holds nothing that calls.
            foreach (var part in node.DescendantNodesAndSelf())
            {
                ISymbol? called;
                Location where;
                switch (part)
                {
                    case BaseObjectCreationExpressionSyntax creation:
                        called = model.GetSymbolInfo(creation, cancellationToken).Symbol;
                        where = creation is ObjectCreationExpressionSyntax { Type: var type } ? type.GetLocation() : creation.GetFirstToken().GetLocation();
                        break;
                    case ConstructorInitializerSyntax initializer:
                        called = model.GetSymbolInfo(initializer, cancellationToken).Symbol;
                        where = initializer.ThisOrBaseKeyword.GetLocation();
                        break;
                    case SimpleNameSyntax name when !IsInNameOf(name) && !IsDeclaredName(name):
                        called = model.GetSymbolInfo(name, cancellationToken).Symbol;
                        if (called is not (IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction or MethodKind.ReducedExtension or MethodKind.DelegateInvoke }
                            or IPropertySymbol or IEventSymbol)) continue;
                        where = name.Identifier.GetLocation();
                        break;
                    case ElementAccessExpressionSyntax element:
                        called = model.GetSymbolInfo(element, cancellationToken).Symbol;
                        if (called is not IPropertySymbol { IsIndexer: true }) continue;
                        where = element.ArgumentList.GetLocation();
                        break;
                    default:
                        continue;
                }
                if (called is null) continue;
                if (called is IMethodSymbol { MethodKind: MethodKind.ReducedExtension } reduced) called = reduced.ReducedFrom ?? called;
                var target = Normalize(called.OriginalDefinition) ?? called.OriginalDefinition;
                calls.TryAdd((where.SourceTree?.FilePath, where.SourceSpan.Start), new(where, target, null));
            }
        }
        return Ordered(calls.Values);
    }

    /// <summary>The member a symbol stands for in a call hierarchy: an accessor is its property or event, a lambda the member it is written in.</summary>
    private static ISymbol? Normalize(ISymbol? symbol)
    {
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda) symbol = lambda.ContainingSymbol;
        return symbol switch
        {
            IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor => accessor.AssociatedSymbol!.OriginalDefinition,
            IMethodSymbol { MethodKind: MethodKind.ReducedExtension } reduced => (reduced.ReducedFrom ?? reduced).OriginalDefinition,
            IMethodSymbol or IPropertySymbol or IEventSymbol => symbol.OriginalDefinition,
            _ => null
        };
    }

    private static bool IsInNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(invocation => invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });

    // The name of a named argument or an object initializer's property assignment is not a call of its own: the assignment is.
    private static bool IsDeclaredName(SimpleNameSyntax name) => name.Parent is NameColonSyntax;

    private static IReadOnlyList<Call> Ordered(IEnumerable<Call> calls) =>
        calls.OrderBy(call => call.Location.SourceTree?.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(call => call.Location.SourceSpan.Start).ToArray();
}
