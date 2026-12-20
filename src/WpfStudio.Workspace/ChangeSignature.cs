using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>What a signature change made of the solution, and what the review should say about it.</summary>
public sealed record SignatureChangeOutcome(Solution Solution, IReadOnlyList<string> Warnings);

/// <summary>
/// Change signature on the public Roslyn API: reorder, remove, rename and add the parameters of a method, constructor, delegate,
/// indexer or local function, together with every override, implementation and base declaration of it, every call, the
/// <c>&lt;param&gt;</c> tags and the crefs that name it. Calls that cannot be rewritten safely (a method group turned into a delegate,
/// a call the compiler could not bind) are listed for review by hand rather than broken silently.
/// </summary>
public static class ChangeSignature
{
    private const int TypeNameLimit = 2000;
    private const int ListedLimit = 8;

    /// <summary>The member at <paramref name="position"/>, its parameters and how far a change reaches.</summary>
    public static async Task<ChangeSignatureInfo> DescribeAsync(Document document, int position, long version, CancellationToken token = default)
    {
        var target = await ResolveAsync(document, position, token).ConfigureAwait(false);
        var family = await FamilyAsync(target, document.Project.Solution, token).ConfigureAwait(false);
        var calls = await FindCallsAsync(family, document.Project.Solution, token).ConfigureAwait(false);
        var declaration = target.Declarations[0];
        var model = await document.Project.Solution.GetDocument(declaration.SyntaxTree)!.GetSemanticModelAsync(token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
        var parameters = ParameterListOf(declaration)!.Parameters.Select(parameter =>
        {
            var modifiers = string.Join(" ", parameter.Modifiers.Select(modifier => modifier.Text));
            return new ChangeSignatureParameter(parameter.Identifier.ValueText, parameter.Type?.ToString() ?? "", modifiers, parameter.Default?.Value.ToString(),
                parameter.Modifiers.Any(SyntaxKind.ParamsKeyword), parameter.Modifiers.Any(SyntaxKind.ThisKeyword));
        }).ToArray();
        var related = family.Where(member => !SymbolEqualityComparer.Default.Equals(member, target.Symbol))
            .Select(member => member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)).Order(StringComparer.Ordinal).ToArray();
        var callSites = calls.Count(call => call.Kind == CallKind.Call);
        var files = calls.Where(call => call.Kind == CallKind.Call).Select(call => call.Document.FilePath ?? call.Document.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new(version, target.Kind, target.Symbol.Name, Prefix(declaration), OpenBracket(declaration), CloseBracket(declaration), parameters,
            callSites, files, related, TypeNamesInScope(model, declaration.SpanStart, token));
    }

    /// <summary>The solution with the new parameter list applied everywhere, or an <see cref="InvalidOperationException"/> saying why it cannot be done safely.</summary>
    public static Task<SignatureChangeOutcome> ApplyAsync(Document document, int position, IReadOnlyList<ChangeSignatureParameterEdit> parameters, CancellationToken token = default) =>
        ApplyAsync(document, position, parameters, null, token);

    /// <summary>
    /// As the public overload. <paramref name="extension"/> lets Introduce parameter give each call its own value and replace the
    /// selected expression in the declaration's body in the same pass.
    /// </summary>
    internal static async Task<SignatureChangeOutcome> ApplyAsync(Document document, int position, IReadOnlyList<ChangeSignatureParameterEdit> parameters,
        SignatureExtension? extension, CancellationToken token)
    {
        var solution = document.Project.Solution;
        var target = await ResolveAsync(document, position, token).ConfigureAwait(false);
        var family = await FamilyAsync(target, solution, token).ConfigureAwait(false);
        var original = ParameterListOf(target.Declarations[0])!.Parameters;
        var plan = Validate(target, original, parameters);
        var warnings = new List<string>();
        if (plan.Unchanged && extension is null) throw new InvalidOperationException("The parameter list is unchanged.");
        var calls = await FindCallsAsync(family, solution, token).ConfigureAwait(false);
        var declarations = new List<(Document Document, SyntaxNode Node, ISymbol Symbol)>();
        foreach (var member in family)
            foreach (var node in DeclarationsOf(member, token))
                if (solution.GetDocument(node.SyntaxTree) is { } owner) declarations.Add((owner, node, member));
        // A parameter that is removed must not be read anywhere a declaration of the family uses it.
        foreach (var (owner, node, member) in declarations)
        {
            var model = await owner.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
            foreach (var use in ParameterUses(node, member, model, token))
                if (plan.Removed.Contains(use.Ordinal) && !(extension?.Replaced is { } replacedNode && replacedNode.SyntaxTree == use.Node.SyntaxTree && replacedNode.Span.Contains(use.Node.Span)))
                {
                    var line = use.Node.GetLocation().GetLineSpan();
                    throw new InvalidOperationException($"Parameter '{original[use.Ordinal].Identifier.ValueText}' is still used in {member.Name} "
                        + $"({Path.GetFileName(line.Path)}, line {line.StartLinePosition.Line + 1}). Remove those uses first, or keep the parameter.");
                }
        }

        // A new or renamed parameter's name the body already uses for something else (a field, say) would quietly start meaning the parameter.
        var newNames = plan.Renamed.Values.Concat(plan.Parameters.Where(parameter => parameter.Original is null).Select(parameter => parameter.Name)).Select(name => name.TrimStart('@')).ToArray();
        if (newNames.Length > 0)
            foreach (var (owner, node, member) in declarations)
            {
                var model = await owner.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
                var uses = ParameterUses(node, member, model, token).Select(use => use.Node).ToHashSet();
                // Introduce parameter replaces its selection with the new name, so the selection's own names are not in the way.
                bool Replaced(SyntaxNode identifier) => extension?.Replaced is { } selection && selection.SyntaxTree == identifier.SyntaxTree && selection.Span.Contains(identifier.Span);
                foreach (var name in newNames)
                    if (UnqualifiedNames(node).FirstOrDefault(identifier => identifier.Identifier.ValueText == name && !uses.Contains(identifier) && !Replaced(identifier)) is { } clash)
                    {
                        var line = clash.GetLocation().GetLineSpan();
                        throw new InvalidOperationException($"'{name}' already means something else in {member.Name} ({Path.GetFileName(line.Path)}, line {line.StartLinePosition.Line + 1}). Choose another name.");
                    }
            }

        var edits = new Dictionary<DocumentId, DocumentEdit>();
        DocumentEdit EditOf(Document owner) => edits.TryGetValue(owner.Id, out var edit) ? edit : edits[owner.Id] = new(owner);
        foreach (var (owner, node, member) in declarations)
        {
            var model = await owner.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
            var edit = EditOf(owner);
            var list = ParameterListOf(node)!;
            // An explicit implementation's or a partial implementation's default value is ignored by the compiler and warned about.
            var partialImplementation = node is MethodDeclarationSyntax partial && partial.Modifiers.Any(SyntaxKind.PartialKeyword) && (partial.Body is not null || partial.ExpressionBody is not null);
            var defaults = !partialImplementation && member is not IMethodSymbol { MethodKind: MethodKind.ExplicitInterfaceImplementation }
                and not IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 };
            edit.Nodes[list] = (_, rewritten) => RewriteParameters((BaseParameterListSyntax)rewritten, plan, defaults);
            foreach (var use in ParameterUses(node, member, model, token))
                if (plan.Renamed.TryGetValue(use.Ordinal, out var name) && use.Node is IdentifierNameSyntax identifier && identifier.Parent is not NameColonSyntax)
                    edit.Nodes[identifier] = (_, rewritten) => ((IdentifierNameSyntax)rewritten).WithIdentifier(SyntaxFactory.Identifier(name).WithTriviaFrom(identifier.Identifier));
            // Its param tags carry this declaration's own names, which an override or implementation may choose differently.
            if (DocumentationOf(node) is { } documentation) edit.Documentation(documentation).Parameters = plan.WithOldNames(list.Parameters);
        }
        if (extension?.Replaced is { } replaced && solution.GetDocument(replaced.SyntaxTree) is { } replacedOwner)
            EditOf(replacedOwner).Nodes[replaced] = (_, _) => extension.Replacement!.WithTriviaFrom(replaced);

        var orderChanged = new List<string>();
        var dropped = new List<string>();
        var byHand = new List<string>();
        foreach (var call in calls)
        {
            token.ThrowIfCancellationRequested();
            var where = Where(call.Node);
            switch (call.Kind)
            {
                case CallKind.Cref:
                    if (call.Node is BaseCrefParameterListSyntax crefList && DocumentationOf(crefList) is { } documentation)
                    {
                        var comment = EditOf(call.Document).Documentation(documentation);
                        comment.Crefs.Add(crefList.Span);
                        comment.CrefPlan = plan;
                    }
                    continue;
                case CallKind.ByHand:
                    byHand.Add(where + ": " + call.Reason);
                    continue;
            }
            var model = await call.Document.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
            var site = MapArguments(call, model, original.Count, token);
            if (site is null)
            {
                byHand.Add(where + ": the compiler could not match its arguments to the parameters");
                continue;
            }
            string? custom = null;
            if (extension?.CallSiteValue is { } value)
            {
                try
                {
                    custom = value(site, model);
                }
                catch (InvalidOperationException problem)
                {
                    throw new InvalidOperationException(problem.Message + " (" + where + ")");
                }
            }
            var arrangement = Arrange(site, plan, custom);
            if (arrangement is null) continue;
            if (arrangement.Value.OrderChanged) orderChanged.Add(where);
            if (arrangement.Value.DroppedSideEffects) dropped.Add(where);
            var edit = EditOf(call.Document);
            var slots = arrangement.Value.Slots;
            switch (call.Node)
            {
                case BaseObjectCreationExpressionSyntax { ArgumentList: null } creation:
                    if (slots.Count > 0) edit.Nodes[creation] = (_, rewritten) => ((BaseObjectCreationExpressionSyntax)rewritten).WithArgumentList(
                        (ArgumentListSyntax)Rearrange(SyntaxFactory.ArgumentList(), slots));
                    break;
                case AttributeSyntax { ArgumentList: null } attribute:
                    if (slots.Count > 0) edit.Nodes[attribute] = (_, rewritten) => ((AttributeSyntax)rewritten).WithArgumentList(
                        (AttributeArgumentListSyntax)Rearrange(SyntaxFactory.AttributeArgumentList(), slots));
                    break;
                default:
                    var arguments = ArgumentListOf(call.Node)!;
                    edit.Nodes[arguments] = (_, rewritten) => Rearrange(rewritten, slots);
                    break;
            }
        }

        var changed = solution;
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var edit in edits.Values)
        {
            var root = await edit.Document.GetSyntaxRootAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# syntax tree is unavailable.");
            var newRoot = edit.Apply(root);
            changed = changed.WithDocumentSyntaxRoot(edit.Document.Id, newRoot);
            // A file linked into two projects must come out the same from both.
            if (edit.Document.FilePath is { } path)
            {
                var text = newRoot.ToFullString();
                if (texts.TryGetValue(path, out var other) && other != text)
                    throw new InvalidOperationException($"The projects that share {Path.GetFileName(path)} would change it differently. Change the signature by hand there.");
                texts[path] = text;
            }
        }

        if (dropped.Count > 0) warnings.Add($"Removed arguments that may have side effects (a call, an assignment, await or new) at {Listed(dropped)}. Check that nothing relied on them.");
        if (orderChanged.Count > 0) warnings.Add($"Arguments with side effects are now evaluated in a different order at {Listed(orderChanged)}.");
        if (byHand.Count > 0) warnings.Add($"Review by hand: {Listed(byHand)}.");
        if (target.Symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary, ReturnsVoid: true, Parameters.Length: 2 })
            warnings.Add("XAML event handler attributes and reflection that name this method are not checked.");
        warnings.AddRange(await NewErrorsAsync(solution, changed, edits.Keys, token).ConfigureAwait(false));
        return new(changed, warnings);
    }

    // ------------------------------------------------------------------ Finding the member

    internal sealed record Target(ISymbol Symbol, string Kind, ImmutableArray<SyntaxNode> Declarations);

    internal static async Task<Target> ResolveAsync(Document document, int position, CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("Open a C# source document first.");
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
        position = Math.Clamp(position, 0, Math.Max(0, root.FullSpan.End - 1));
        var at = root.FindToken(position);
        ISymbol? symbol = null;
        // On a declaration's header (from its first token to the end of its parameter list) the declaration is meant.
        foreach (var node in at.Parent?.AncestorsAndSelf() ?? [])
        {
            if (node is BlockSyntax or ArrowExpressionClauseSyntax or AccessorListSyntax) break;
            if (node is TypeDeclarationSyntax { ParameterList: { } primary } type && position >= type.SpanStart && position <= primary.Span.End)
                throw new InvalidOperationException(PrimaryConstructorProblem(type));
            if (ParameterListOf(node) is { } list && node is not TypeDeclarationSyntax && position >= node.SpanStart && position <= list.Span.End)
            {
                symbol = model.GetDeclaredSymbol(node, token);
                break;
            }
            if (node is MemberDeclarationSyntax) break;
        }
        if (symbol is null)
        {
            symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, token).ConfigureAwait(false);
            if (Normalize(symbol) is null)
            {
                // On a call's name or inside its arguments: the called member, as signature help reads it.
                symbol = null;
                foreach (var node in at.Parent?.AncestorsAndSelf() ?? [])
                {
                    if (node is StatementSyntax or MemberDeclarationSyntax) break;
                    if (node is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or ElementAccessExpressionSyntax
                        or AttributeSyntax or PrimaryConstructorBaseTypeSyntax && Normalize(model.GetSymbolInfo(node, token).Symbol) is { } called)
                    {
                        symbol = called;
                        break;
                    }
                }
            }
        }
        symbol = Normalize(symbol);
        if (symbol is null)
        {
            // Anywhere else in a member's body: the member itself.
            var enclosing = at.Parent?.AncestorsAndSelf().FirstOrDefault(node => node is LocalFunctionStatementSyntax or BaseMethodDeclarationSyntax or IndexerDeclarationSyntax or DelegateDeclarationSyntax);
            symbol = enclosing is null ? null : Normalize(model.GetDeclaredSymbol(enclosing, token));
        }
        if (symbol is null) throw new InvalidOperationException("Place the caret on a method, constructor, delegate, indexer or local function, or on a call to one.");
        var kind = symbol switch
        {
            IPropertySymbol => "Indexer",
            IMethodSymbol { MethodKind: MethodKind.Constructor } => "Constructor",
            IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } => "Delegate",
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } => "Local function",
            IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } => "Method",
            IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => throw new InvalidOperationException("An operator's parameters are fixed by the operator it declares."),
            IMethodSymbol { MethodKind: MethodKind.StaticConstructor or MethodKind.Destructor } => throw new InvalidOperationException("Static constructors and finalizers take no parameters."),
            _ => throw new InvalidOperationException("Place the caret on a method, constructor, delegate, indexer or local function, or on a call to one.")
        };
        var declarations = DeclarationsOf(symbol, token);
        if (declarations.IsEmpty) throw new InvalidOperationException($"{symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)} has no declaration in the solution's source; its parameters cannot change.");
        foreach (var declaration in declarations)
        {
            if (declaration is TypeDeclarationSyntax type) throw new InvalidOperationException(PrimaryConstructorProblem(type));
            if (ParameterListOf(declaration) is null) throw new InvalidOperationException($"{symbol.Name} has no parameter list to change.");
            if (document.Project.Solution.GetDocument(declaration.SyntaxTree) is null || IsGenerated(declaration.SyntaxTree.FilePath))
                throw new InvalidOperationException($"{symbol.Name} is declared in generated code; change its source instead.");
        }
        return new(symbol, kind, declarations);
    }

    private static bool IsGenerated(string? path) => path is not null && (path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) || GeneratedPaths.IsIntermediate(path));

    private static string PrimaryConstructorProblem(TypeDeclarationSyntax type) => type is RecordDeclarationSyntax
        ? "A record's positional parameters are also its properties and its Deconstruct method. Change them by hand."
        : "Primary constructor parameters are captured by the whole type. Change them by hand.";

    private static ISymbol? Normalize(ISymbol? symbol) => symbol switch
    {
        IParameterSymbol { ContainingSymbol: IMethodSymbol { AssociatedSymbol: IPropertySymbol { IsIndexer: true } indexer } } => Normalize(indexer),
        IParameterSymbol parameter => Normalize(parameter.ContainingSymbol),
        INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invoke } => invoke.OriginalDefinition,
        IMethodSymbol { ReducedFrom: { } reduced } => Normalize(reduced),
        IMethodSymbol { PartialDefinitionPart: { } definition } => definition.OriginalDefinition,
        IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet, AssociatedSymbol: IPropertySymbol { IsIndexer: true } indexer } => Normalize(indexer),
        IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise } => null,
        IMethodSymbol method => method.OriginalDefinition,
        IPropertySymbol { IsIndexer: true } indexer => indexer.OriginalDefinition,
        _ => null
    };

    /// <summary>The declarations of a member: both parts of a partial method, and the delegate declaration of a delegate's Invoke.</summary>
    private static ImmutableArray<SyntaxNode> DeclarationsOf(ISymbol symbol, CancellationToken token)
    {
        var owner = symbol is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke ? invoke.ContainingType : symbol;
        var references = owner.DeclaringSyntaxReferences.AsEnumerable();
        if (symbol is IMethodSymbol { PartialImplementationPart: { } implementation }) references = references.Concat(implementation.DeclaringSyntaxReferences);
        return [.. references.Select(reference => reference.GetSyntax(token))];
    }

    /// <summary>
    /// The member with every member whose parameters must change together with it: what it overrides or implements, and what
    /// overrides or implements those, in the whole solution.
    /// </summary>
    internal static async Task<ImmutableArray<ISymbol>> FamilyAsync(Target target, Solution solution, CancellationToken token)
    {
        var family = new List<ISymbol>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<ISymbol>();
        void Add(ISymbol? member)
        {
            if (member is not null && seen.Add(member.OriginalDefinition))
            {
                queue.Enqueue(member.OriginalDefinition);
                family.Add(member.OriginalDefinition);
            }
        }
        Add(target.Symbol);
        while (queue.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var member = queue.Dequeue();
            if (member is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.DelegateInvoke or MethodKind.Constructor } || member.IsStatic) continue;
            switch (member)
            {
                case IMethodSymbol method:
                    Add(method.OverriddenMethod);
                    foreach (var implemented in method.ExplicitInterfaceImplementations) Add(implemented);
                    break;
                case IPropertySymbol property:
                    Add(property.OverriddenProperty);
                    foreach (var implemented in property.ExplicitInterfaceImplementations) Add(implemented);
                    break;
            }
            if (member.ContainingType is { TypeKind: not TypeKind.Interface } type && member.Kind is SymbolKind.Method or SymbolKind.Property)
                foreach (var contract in type.AllInterfaces)
                    foreach (var candidate in contract.GetMembers(member.Name))
                        if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(candidate)?.OriginalDefinition, member)) Add(candidate);
            foreach (var overriding in await SymbolFinder.FindOverridesAsync(member, solution, cancellationToken: token).ConfigureAwait(false)) Add(overriding);
            if (member.ContainingType?.TypeKind == TypeKind.Interface)
                foreach (var implementation in await SymbolFinder.FindImplementationsAsync(member, solution, cancellationToken: token).ConfigureAwait(false)) Add(implementation);
        }
        foreach (var member in family)
            if (!member.Locations.Any(location => location.IsInSource))
                throw new InvalidOperationException(SymbolEqualityComparer.Default.Equals(member, target.Symbol.OriginalDefinition)
                    ? $"{member.Name} is declared outside the solution; its parameters cannot change."
                    : $"{target.Symbol.Name} overrides or implements {member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)}, which is declared outside the solution, so its parameters cannot change.");
            else if (member.Locations.Any(location => location.SourceTree is { } tree && (IsGenerated(tree.FilePath) || solution.GetDocument(tree) is null)))
                throw new InvalidOperationException($"{member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)} is declared in generated code, which the change cannot edit.");
        return [.. family];
    }

    // ------------------------------------------------------------------ Finding the calls

    internal enum CallKind { Call, Cref, ByHand }

    internal sealed record CallSite(Document Document, SyntaxNode Node, CallKind Kind, string? Reason = null);

    /// <summary>Every place that names a member of the family: calls to rewrite, crefs, and uses that need a person.</summary>
    internal static async Task<IReadOnlyList<CallSite>> FindCallsAsync(ImmutableArray<ISymbol> family, Solution solution, CancellationToken token)
    {
        var found = new Dictionary<(DocumentId, SyntaxNode), CallSite>();
        var members = new HashSet<ISymbol>(family, SymbolEqualityComparer.Default);
        foreach (var member in family)
        {
            var searched = member is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke ? invoke.ContainingType : member;
            foreach (var referenced in await SymbolFinder.FindReferencesAsync(searched, solution, token).ConfigureAwait(false))
                foreach (var location in referenced.Locations)
                {
                    if (location.IsCandidateLocation || location.Document.FilePath is { } path && IsGenerated(path)) continue;
                    var root = await location.Document.GetSyntaxRootAsync(token).ConfigureAwait(false);
                    if (root is null) continue;
                    var node = root.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
                    var site = Classify(location.Document, node, location.Location.SourceSpan, searched is INamedTypeSymbol);
                    if (site is not null) found.TryAdd((location.Document.Id, site.Node), site);
                }
            // A delegate is called through its instances, which name the delegate's type only where they are declared.
            if (member is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } delegateInvoke)
                foreach (var site in await FindDelegateCallsAsync(delegateInvoke, solution, token).ConfigureAwait(false))
                    found.TryAdd((site.Document.Id, site.Node), site);
        }
        // Keep only calls the compiler binds to the family; anything else that merely contains a name of it is left alone.
        var calls = new List<CallSite>();
        foreach (var site in found.Values)
        {
            if (site.Kind != CallKind.Call)
            {
                calls.Add(site);
                continue;
            }
            var model = await site.Document.GetSemanticModelAsync(token).ConfigureAwait(false);
            var bound = model is null ? null : Normalize(BoundSymbol(site.Node, model, token));
            if (bound is not null && members.Contains(bound)) calls.Add(site);
            else if (bound is null) calls.Add(site with { Kind = CallKind.ByHand, Reason = "the compiler could not bind this call" });
        }
        return [.. calls.OrderBy(call => call.Document.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(call => call.Node.SpanStart)];
    }

    private static CallSite? Classify(Document document, SyntaxNode node, Microsoft.CodeAnalysis.Text.TextSpan span, bool delegateType)
    {
        if (node.IsPartOfStructuredTrivia() || node.FirstAncestorOrSelf<DocumentationCommentTriviaSyntax>(ascendOutOfTrivia: false) is not null)
        {
            var cref = node.AncestorsAndSelf(ascendOutOfTrivia: false).OfType<CrefSyntax>().FirstOrDefault();
            var list = cref switch
            {
                NameMemberCrefSyntax name => (BaseCrefParameterListSyntax?)name.Parameters,
                IndexerMemberCrefSyntax indexer => indexer.Parameters,
                QualifiedCrefSyntax { Member: NameMemberCrefSyntax name } => name.Parameters,
                QualifiedCrefSyntax { Member: IndexerMemberCrefSyntax indexer } => indexer.Parameters,
                _ => null
            };
            return list is null || delegateType ? null : new(document, list, CallKind.Cref);
        }
        // A delegate's type named in a declaration is not a call of it.
        if (delegateType) return null;
        for (var current = node; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case InvocationExpressionSyntax invocation when invocation.Expression.Span.Contains(span):
                    return IsNameOf(invocation) ? null : new(document, invocation, CallKind.Call);
                case InvocationExpressionSyntax invocation when IsNameOf(invocation):
                    return null;
                case BaseObjectCreationExpressionSyntax creation when creation.ArgumentList is null || !creation.ArgumentList.Span.Contains(span):
                    return creation.Initializer?.Span.Contains(span) == true ? null : new(document, creation, CallKind.Call);
                case ConstructorInitializerSyntax initializer when !initializer.ArgumentList.Span.Contains(span):
                    return new(document, initializer, CallKind.Call);
                case PrimaryConstructorBaseTypeSyntax baseType when !baseType.ArgumentList.Span.Contains(span):
                    return new(document, baseType, CallKind.Call);
                case ElementAccessExpressionSyntax access:
                    return new(document, access, CallKind.Call);
                case AttributeSyntax attribute when attribute.Name.Span.Contains(span):
                    return new(document, attribute, CallKind.Call);
                case ArgumentSyntax or EqualsValueClauseSyntax or AssignmentExpressionSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax or CastExpressionSyntax:
                    return new(document, node, CallKind.ByHand, "used as a method group; the delegate it becomes must match the new parameters");
                case StatementSyntax or MemberDeclarationSyntax:
                    return null;
            }
        }
        return null;
    }

    private static bool IsNameOf(InvocationExpressionSyntax invocation) =>
        invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && invocation.ArgumentList.Arguments.Count == 1;

    /// <summary>The most members whose declared type names the delegate that are followed to the documents using them.</summary>
    internal const int DelegateCarrierLimit = 500;

    /// <summary>
    /// Invocations of a delegate's instances, bound by the compiler to its <c>Invoke</c>. An instance can be called in a document that never
    /// names the delegate's type (<c>var</c>, a factory's return value, a lambda's parameter, another type's field), but it always comes
    /// from a member whose declaration does: the documents searched are those naming the type and those using any such member.
    /// That is one step: past <see cref="DelegateCarrierLimit"/> such members the rest are not followed, and the result says so.
    /// </summary>
    private static async Task<IReadOnlyList<CallSite>> FindDelegateCallsAsync(IMethodSymbol invoke, Solution solution, CancellationToken token)
    {
        var sites = new List<CallSite>();
        var documents = new HashSet<DocumentId>();
        var carriers = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var referenced in await SymbolFinder.FindReferencesAsync(invoke.ContainingType, solution, token).ConfigureAwait(false))
            foreach (var location in referenced.Locations)
            {
                documents.Add(location.Document.Id);
                if (await location.Document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root
                    || await location.Document.GetSemanticModelAsync(token).ConfigureAwait(false) is not { } model) continue;
                foreach (var carrier in CarriersAt(root.FindNode(location.Location.SourceSpan, getInnermostNodeForTie: true), model, token))
                    if (!SymbolEqualityComparer.Default.Equals(carrier, invoke.ContainingType)) carriers.Add(carrier);
            }
        var followed = 0;
        foreach (var carrier in carriers)
        {
            if (++followed > DelegateCarrierLimit)
            {
                if (invoke.ContainingType.DeclaringSyntaxReferences.FirstOrDefault() is { } declaration && solution.GetDocument(declaration.SyntaxTree) is { } owner)
                    sites.Add(new(owner, await declaration.GetSyntaxAsync(token).ConfigureAwait(false), CallKind.ByHand,
                        $"{carriers.Count} members hold, return or take this delegate; calls through those past the first {DelegateCarrierLimit} were not searched"));
                break;
            }
            foreach (var referenced in await SymbolFinder.FindReferencesAsync(carrier, solution, token).ConfigureAwait(false))
                foreach (var location in referenced.Locations) documents.Add(location.Document.Id);
        }
        foreach (var id in documents)
        {
            var document = solution.GetDocument(id);
            if (document is null || document.FilePath is { } path && IsGenerated(path) || await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root
                || await document.GetSemanticModelAsync(token).ConfigureAwait(false) is not { } model) continue;
            foreach (var node in root.DescendantNodes())
            {
                if (node is InvocationExpressionSyntax invocation && Normalize(model.GetSymbolInfo(invocation, token).Symbol) is IMethodSymbol called
                    && SymbolEqualityComparer.Default.Equals(called, invoke))
                    sites.Add(new(document, invocation, CallKind.Call));
                else if (node is AnonymousFunctionExpressionSyntax lambda && SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(lambda, token).ConvertedType?.OriginalDefinition, invoke.ContainingType))
                    sites.Add(new(document, lambda, CallKind.ByHand, "a lambda or anonymous method of this delegate type; its parameters must follow the new order"));
            }
        }
        return sites;
    }

    /// <summary>
    /// The members whose declaration (not body) names a type at <paramref name="node"/>: a field, property, event or method that
    /// holds, returns or takes the type, or a type that derives from or wraps it.
    /// </summary>
    private static IEnumerable<ISymbol> CarriersAt(SyntaxNode node, SemanticModel model, CancellationToken token)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case BlockSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or AttributeListSyntax:
                    yield break;
                case BaseFieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                        if (model.GetDeclaredSymbol(variable, token) is { } symbol) yield return symbol;
                    yield break;
                case MemberDeclarationSyntax member and not BaseNamespaceDeclarationSyntax:
                    if (model.GetDeclaredSymbol(member, token) is { } declared) yield return declared;
                    yield break;
            }
        }
    }

    private static ISymbol? BoundSymbol(SyntaxNode call, SemanticModel model, CancellationToken token) => call switch
    {
        AttributeSyntax attribute => model.GetSymbolInfo(attribute, token).Symbol,
        _ => model.GetSymbolInfo(call, token).Symbol
    };

    // ------------------------------------------------------------------ The new parameter list

    /// <summary>The checked new parameter list: where each slot comes from, and what was removed or renamed.</summary>
    internal sealed class Plan
    {
        public required IReadOnlyList<ChangeSignatureParameterEdit> Parameters { get; init; }
        public required HashSet<int> Removed { get; init; }
        public required Dictionary<int, string> Renamed { get; init; }
        public required IReadOnlyList<string> OldNames { get; init; }
        public bool Unchanged { get; init; }
        /// <summary>The extension method's <c>this</c> parameter, which stays first and is the receiver of a reduced call.</summary>
        public bool HasThis { get; init; }

        /// <summary>The same plan read against another declaration of the family, whose parameters may have other names.</summary>
        public Plan WithOldNames(SeparatedSyntaxList<ParameterSyntax> declared) => declared.Count != OldNames.Count ? this : new()
        {
            Parameters = Parameters, Removed = Removed, Renamed = Renamed, Unchanged = Unchanged, HasThis = HasThis,
            OldNames = [.. declared.Select(parameter => parameter.Identifier.ValueText)]
        };
    }

    internal static Plan Validate(Target target, SeparatedSyntaxList<ParameterSyntax> original, IReadOnlyList<ChangeSignatureParameterEdit> parameters)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var used = new HashSet<int>();
        var optional = false;
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            var name = parameter.Name.StartsWith('@') ? parameter.Name[1..] : parameter.Name;
            if (!SyntaxFacts.IsValidIdentifier(name) || !parameter.Name.StartsWith('@') && SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None)
                throw new InvalidOperationException($"'{parameter.Name}' is not a valid parameter name.");
            if (!names.Add(name)) throw new InvalidOperationException($"Two parameters are named '{name}'.");
            ParameterSyntax? source = null;
            if (parameter.Original is int at)
            {
                if (at < 0 || at >= original.Count || !used.Add(at)) throw new InvalidOperationException("The parameter list no longer matches the declaration. Open Change signature again.");
                source = original[at];
                if (source.Modifiers.Any(SyntaxKind.ThisKeyword) && index != 0) throw new InvalidOperationException("The 'this' parameter of an extension method must stay first.");
                if (source.Modifiers.Any(SyntaxKind.ParamsKeyword) && index != parameters.Count - 1) throw new InvalidOperationException("A params parameter must stay last.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(parameter.Type) || SyntaxFactory.ParseTypeName(parameter.Type) is var type && (type.ContainsDiagnostics || type.ToString() != parameter.Type.Trim()))
                    throw new InvalidOperationException($"'{parameter.Type}' is not a type name.");
                if (parameter.DefaultValue is { Length: > 0 } defaultValue && !IsExpression(defaultValue))
                    throw new InvalidOperationException($"The default value of '{name}' is not a C# expression.");
                if (parameter.CallSiteValue is { Length: > 0 } value && !IsExpression(value))
                    throw new InvalidOperationException($"The value for '{name}' at the calls is not a C# expression.");
                if (string.IsNullOrWhiteSpace(parameter.CallSiteValue) && string.IsNullOrWhiteSpace(parameter.DefaultValue))
                    throw new InvalidOperationException($"Give '{name}' a value for the calls, or a default value.");
                if (target.Symbol is IMethodSymbol { IsExtensionMethod: true } && index == 0) throw new InvalidOperationException("The 'this' parameter of an extension method must stay first.");
            }
            var isOptional = source is null ? !string.IsNullOrWhiteSpace(parameter.DefaultValue) : source.Default is not null;
            var isParams = source?.Modifiers.Any(SyntaxKind.ParamsKeyword) == true;
            if (optional && !isOptional && !isParams)
                throw new InvalidOperationException($"'{name}' has no default value, so it cannot follow a parameter that has one.");
            optional |= isOptional;
        }
        var thisParameter = original.Count > 0 && original[0].Modifiers.Any(SyntaxKind.ThisKeyword);
        if (thisParameter && !used.Contains(0)) throw new InvalidOperationException("The 'this' parameter of an extension method cannot be removed.");
        var removed = Enumerable.Range(0, original.Count).Where(index => !used.Contains(index)).ToHashSet();
        var renamed = new Dictionary<int, string>();
        foreach (var parameter in parameters)
            if (parameter.Original is int at && parameter.Name != original[at].Identifier.ValueText && parameter.Name != original[at].Identifier.Text) renamed[at] = parameter.Name;
        var unchanged = removed.Count == 0 && renamed.Count == 0 && parameters.Count == original.Count && parameters.Select((parameter, index) => parameter.Original == index).All(same => same);
        return new() { Parameters = parameters, Removed = removed, Renamed = renamed, OldNames = [.. original.Select(parameter => parameter.Identifier.ValueText)], Unchanged = unchanged, HasThis = thisParameter };
    }

    private static bool IsExpression(string text)
    {
        var expression = SyntaxFactory.ParseExpression(text);
        return !expression.ContainsDiagnostics && expression.FullSpan.Length == text.Length && expression.ToString() == text.Trim();
    }

    private static BaseParameterListSyntax RewriteParameters(BaseParameterListSyntax list, Plan plan, bool defaults)
    {
        var parameters = list.Parameters;
        var items = new List<ParameterSyntax>();
        foreach (var parameter in plan.Parameters)
        {
            if (parameter.Original is int at)
            {
                var existing = parameters[at];
                items.Add(plan.Renamed.TryGetValue(at, out var name) ? existing.WithIdentifier(SyntaxFactory.Identifier(name).WithTriviaFrom(existing.Identifier)) : existing);
            }
            else
            {
                var text = parameter.Type!.Trim() + " " + parameter.Name + (defaults && !string.IsNullOrWhiteSpace(parameter.DefaultValue) ? " = " + parameter.DefaultValue!.Trim() : "");
                items.Add(SyntaxFactory.ParseParameterList("(" + text + ")").Parameters[0]);
            }
        }
        return list.WithParameters(Separate(items, parameters.GetWithSeparators()));
    }

    /// <summary>
    /// Lays out a rearranged list in the original's slots: the n-th item takes the n-th original item's leading trivia and the n-th
    /// separator, so that a list written one item per line stays that way, and the last item keeps what preceded the bracket.
    /// </summary>
    private static SeparatedSyntaxList<T> Separate<T>(IReadOnlyList<T> items, SyntaxNodeOrTokenList original) where T : SyntaxNode
    {
        var oldItems = original.Where(item => item.IsNode).Select(item => item.AsNode()!).ToArray();
        var oldSeparators = original.Where(item => item.IsToken).Select(item => item.AsToken()).ToArray();
        var multiline = oldItems.Skip(1).Any(item => item.GetLeadingTrivia().Any(SyntaxKind.EndOfLineTrivia) || item.GetLeadingTrivia().Any(SyntaxKind.WhitespaceTrivia))
            && oldSeparators.Any(separator => separator.TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia));
        var nodes = new List<SyntaxNodeOrToken>();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var leading = index < oldItems.Length ? oldItems[index].GetLeadingTrivia()
                : index > 0 && multiline && oldItems.Length > 1 ? oldItems[^1].GetLeadingTrivia() : default;
            var trailing = index == items.Count - 1 && oldItems.Length > 0 ? oldItems[^1].GetTrailingTrivia()
                : index < oldItems.Length - 1 ? oldItems[index].GetTrailingTrivia() : default;
            nodes.Add(item.WithLeadingTrivia(leading).WithTrailingTrivia(trailing));
            if (index < items.Count - 1)
                nodes.Add(index < oldSeparators.Length ? oldSeparators[index]
                    : oldSeparators.Length > 0 && multiline ? oldSeparators[^1]
                    : SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space));
        }
        return SyntaxFactory.SeparatedList<T>(nodes);
    }

    // ------------------------------------------------------------------ Calls

    /// <summary>A call's arguments by the parameter they go to. A params parameter given in expanded form has several.</summary>
    internal sealed record SiteArguments(CallSite Call, SemanticModel Model, IReadOnlyList<SyntaxNode> Arguments, IReadOnlyDictionary<int, IReadOnlyList<int>> ByParameter,
        int? ExpandedParameter, bool Reduced, IReadOnlyList<IParameterSymbol> Parameters, IReadOnlyList<SyntaxNode> Trailing);

    internal static SiteArguments? MapArguments(CallSite call, SemanticModel model, int parameterCount, CancellationToken token)
    {
        var operation = model.GetOperation(call.Node, token);
        if (operation is IAttributeOperation attribute) operation = attribute.Operation;
        ImmutableArray<IArgumentOperation> arguments;
        ImmutableArray<IParameterSymbol> parameters;
        switch (operation)
        {
            case IInvocationOperation invocation:
                arguments = invocation.Arguments;
                parameters = invocation.TargetMethod.Parameters;
                break;
            case IObjectCreationOperation { Constructor: { } constructor } creation:
                arguments = creation.Arguments;
                parameters = constructor.Parameters;
                break;
            case IPropertyReferenceOperation property:
                arguments = property.Arguments;
                parameters = property.Property.Parameters;
                break;
            default:
                return null;
        }
        var list = ArgumentListOf(call.Node);
        var syntax = list switch
        {
            BaseArgumentListSyntax plain => plain.Arguments.Cast<SyntaxNode>().ToArray(),
            AttributeArgumentListSyntax attributes => attributes.Arguments.Cast<SyntaxNode>().ToArray(),
            _ => []
        };
        // Attribute property assignments (Name = value) are not constructor arguments; they stay at the end.
        var trailing = syntax.OfType<AttributeArgumentSyntax>().Where(argument => argument.NameEquals is not null).Cast<SyntaxNode>().ToArray();
        var positions = new Dictionary<SyntaxNode, int>();
        for (var index = 0; index < syntax.Length; index++) positions[syntax[index]] = index;
        var reduced = call.Node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax } && model.GetSymbolInfo(call.Node, token).Symbol is IMethodSymbol { ReducedFrom: not null };
        var byParameter = new Dictionary<int, IReadOnlyList<int>>();
        int? expanded = null;
        var claimed = new HashSet<int>();
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter) return null;
            if (argument.ArgumentKind == ArgumentKind.DefaultValue) continue;
            // A params argument the compiler built from the elements written one by one: those are the elements.
            if (argument.ArgumentKind is ArgumentKind.ParamArray or ArgumentKind.ParamCollection)
            {
                expanded = parameter.Ordinal;
                continue;
            }
            var node = argument.Syntax is ArgumentSyntax or AttributeArgumentSyntax ? argument.Syntax : argument.Syntax.Parent as AttributeArgumentSyntax;
            if (node is not null && positions.TryGetValue(node, out var at))
            {
                byParameter[parameter.Ordinal] = [at];
                claimed.Add(at);
            }
            else if (reduced && parameter.Ordinal == 0) continue;
            else return null;
        }
        if (expanded is int paramsOrdinal)
        {
            var elements = Enumerable.Range(0, syntax.Length).Where(index => !claimed.Contains(index) && !trailing.Contains(syntax[index])).ToArray();
            if (elements.Length > 0) byParameter[paramsOrdinal] = elements;
            else expanded = null;
        }
        if (byParameter.Keys.Any(ordinal => ordinal >= parameterCount)) return null;
        return new(call, model, syntax, byParameter, expanded, reduced, parameters, trailing);
    }

    /// <summary>One argument of a rewritten call: an existing one by its index, or new text.</summary>
    internal readonly record struct Slot(int? Existing, string? Text, string? Name, string? ArrayType = null, IReadOnlyList<int>? Elements = null);

    private static (List<Slot> Slots, bool OrderChanged, bool DroppedSideEffects)? Arrange(SiteArguments site, Plan plan, string? custom)
    {
        var slots = new List<Slot>();
        var gap = false;
        var named = false;
        for (var index = site.Reduced && plan.HasThis ? 1 : 0; index < plan.Parameters.Count; index++)
        {
            var parameter = plan.Parameters[index];
            if (parameter.Original is int at)
            {
                if (!site.ByParameter.TryGetValue(at, out var given))
                {
                    gap = true;
                    continue;
                }
                // An override or implementation may name its parameters differently: a named argument takes the name of the member
                // the call binds to, which keeps it unless this change renames it.
                var argumentName = plan.Renamed.TryGetValue(at, out var renamed) ? renamed : site.Parameters.ElementAtOrDefault(at)?.Name ?? parameter.Name;
                var expandedHere = site.ExpandedParameter == at;
                if (expandedHere && gap)
                {
                    // A params list given element by element cannot be named; it becomes an array.
                    var element = site.Parameters.ElementAtOrDefault(at)?.Type is IArrayTypeSymbol array
                        ? array.ElementType.ToMinimalDisplayString(site.Model, site.Call.Node.SpanStart) : "object";
                    slots.Add(new(null, null, argumentName, element, given));
                    continue;
                }
                if (expandedHere)
                {
                    foreach (var element in given) slots.Add(new(element, null, null));
                    continue;
                }
                var existing = site.Arguments[given[0]];
                var asNamed = gap || NameOf(existing) is not null;
                named |= asNamed;
                slots.Add(new(given[0], null, asNamed ? argumentName : null));
            }
            else
            {
                var value = custom ?? parameter.CallSiteValue;
                if (string.IsNullOrWhiteSpace(value))
                {
                    gap = true;
                    continue;
                }
                // After a named argument a new one is named too, which reads better and stays valid wherever the others move.
                slots.Add(new(null, value.Trim(), parameter.Named || gap || named ? parameter.Name : null));
                named |= parameter.Named || gap;
            }
        }
        foreach (var trailing in site.Trailing) slots.Add(new(site.Arguments.ToList().IndexOf(trailing), null, null, null));
        var before = site.Arguments.Select((argument, index) => index).ToArray();
        var after = slots.SelectMany(slot => slot.Existing is int at ? [at] : slot.Elements ?? []).ToArray();
        var kept = before.Where(after.Contains).ToArray();
        bool Effects(int index) => HasSideEffects(site.Arguments[index]);
        var orderChanged = !kept.SequenceEqual(after) && after.Any(Effects) && after.Length > 1;
        var dropped = before.Except(after).Any(Effects);
        var unchanged = slots.Count == site.Arguments.Count && slots.Select((slot, index) => slot.Existing == index && slot.Elements is null && slot.Text is null
            && (slot.Name ?? "") == (NameOf(site.Arguments[index]) ?? "")).All(same => same);
        if (unchanged) return null;
        return (slots, orderChanged, dropped);
    }

    private static string? NameOf(SyntaxNode argument) => argument switch
    {
        ArgumentSyntax { NameColon: { } name } => name.Name.Identifier.ValueText,
        AttributeArgumentSyntax { NameColon: { } name } => name.Name.Identifier.ValueText,
        _ => null
    };

    internal static bool HasSideEffects(SyntaxNode argument) => argument.DescendantNodesAndSelf(node => node is not AnonymousFunctionExpressionSyntax).Any(node => node switch
    {
        InvocationExpressionSyntax invocation => !IsNameOf(invocation),
        BaseObjectCreationExpressionSyntax or AssignmentExpressionSyntax or AwaitExpressionSyntax or ThrowExpressionSyntax => true,
        PrefixUnaryExpressionSyntax unary => unary.IsKind(SyntaxKind.PreIncrementExpression) || unary.IsKind(SyntaxKind.PreDecrementExpression),
        PostfixUnaryExpressionSyntax unary => unary.IsKind(SyntaxKind.PostIncrementExpression) || unary.IsKind(SyntaxKind.PostDecrementExpression),
        _ => false
    });

    private static SyntaxNode Rearrange(SyntaxNode list, IReadOnlyList<Slot> slots)
    {
        switch (list)
        {
            case BaseArgumentListSyntax arguments:
            {
                var existing = arguments.Arguments;
                var items = slots.Select(slot => slot switch
                {
                    { Elements: { } elements } => WithName(SyntaxFactory.Argument(ArrayOf(slot.ArrayType!, elements.Select(element => existing[element].Expression))), slot.Name),
                    { Existing: int at } => WithName(existing[at], slot.Name),
                    _ => WithName(SyntaxFactory.Argument(SyntaxFactory.ParseExpression(slot.Text!)), slot.Name)
                }).ToArray();
                return arguments.WithArguments(Separate(items, existing.GetWithSeparators()));
            }
            case AttributeArgumentListSyntax attributes:
            {
                var existing = attributes.Arguments;
                var items = slots.Select(slot => slot switch
                {
                    { Elements: { } elements } => WithName(SyntaxFactory.AttributeArgument(ArrayOf(slot.ArrayType!, elements.Select(element => existing[element].Expression))), slot.Name),
                    { Existing: int at } => WithName(existing[at], slot.Name),
                    _ => WithName(SyntaxFactory.AttributeArgument(SyntaxFactory.ParseExpression(slot.Text!)), slot.Name)
                }).ToArray();
                return attributes.WithArguments(Separate(items, existing.GetWithSeparators()));
            }
        }
        return list;
    }

    private static ExpressionSyntax ArrayOf(string elementType, IEnumerable<ExpressionSyntax> elements) =>
        SyntaxFactory.ParseExpression($"new {elementType}[] {{ {string.Join(", ", elements.Select(element => element.WithoutTrivia().ToString()))} }}");

    private static ArgumentSyntax WithName(ArgumentSyntax argument, string? name) => name is null
        ? argument.WithNameColon(null).WithLeadingTrivia(argument.GetLeadingTrivia())
        : argument.WithNameColon(SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(name)).WithTrailingTrivia(SyntaxFactory.Space)).WithLeadingTrivia(argument.GetLeadingTrivia());

    private static AttributeArgumentSyntax WithName(AttributeArgumentSyntax argument, string? name) => argument.NameEquals is not null ? argument : name is null
        ? argument.WithNameColon(null).WithLeadingTrivia(argument.GetLeadingTrivia())
        : argument.WithNameColon(SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(name)).WithTrailingTrivia(SyntaxFactory.Space)).WithLeadingTrivia(argument.GetLeadingTrivia());

    // ------------------------------------------------------------------ Declarations

    internal static BaseParameterListSyntax? ParameterListOf(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax method => method.ParameterList,
        DelegateDeclarationSyntax @delegate => @delegate.ParameterList,
        LocalFunctionStatementSyntax local => local.ParameterList,
        IndexerDeclarationSyntax indexer => indexer.ParameterList,
        TypeDeclarationSyntax type => type.ParameterList,
        _ => null
    };

    private static SyntaxNode? ArgumentListOf(SyntaxNode call) => call switch
    {
        InvocationExpressionSyntax invocation => invocation.ArgumentList,
        BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
        ConstructorInitializerSyntax initializer => initializer.ArgumentList,
        PrimaryConstructorBaseTypeSyntax baseType => baseType.ArgumentList,
        ElementAccessExpressionSyntax access => access.ArgumentList,
        AttributeSyntax attribute => attribute.ArgumentList,
        _ => null
    };

    private static string Prefix(SyntaxNode declaration)
    {
        var list = ParameterListOf(declaration)!;
        var start = declaration is MemberDeclarationSyntax member && member.AttributeLists.Count > 0 ? member.AttributeLists.Last().Span.End
            : declaration is LocalFunctionStatementSyntax local && local.AttributeLists.Count > 0 ? local.AttributeLists.Last().Span.End : declaration.SpanStart;
        var text = declaration.SyntaxTree.GetText().ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, list.SpanStart));
        return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string OpenBracket(SyntaxNode declaration) => declaration is IndexerDeclarationSyntax ? "[" : "(";
    private static string CloseBracket(SyntaxNode declaration) => declaration is IndexerDeclarationSyntax ? "]" : ")";

    /// <summary>The simple names of the types and predefined types usable at <paramref name="position"/>, for picking a new parameter's type.</summary>
    private static IReadOnlyList<string> TypeNamesInScope(SemanticModel model, int position, CancellationToken token)
    {
        string[] predefined = ["bool", "byte", "char", "decimal", "double", "float", "int", "long", "object", "sbyte", "short", "string", "uint", "ulong", "ushort", "nint", "nuint"];
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var symbol in model.LookupNamespacesAndTypes(position))
        {
            token.ThrowIfCancellationRequested();
            if (symbol is not INamedTypeSymbol { CanBeReferencedByName: true } type || type.SpecialType != SpecialType.None && predefined.Contains(type.ToDisplayString())) continue;
            if (!model.Compilation.IsSymbolAccessibleWithin(type, model.Compilation.Assembly)) continue;
            names.Add(type.ToMinimalDisplayString(model, position));
            if (names.Count >= TypeNameLimit) break;
        }
        return [.. predefined, .. names];
    }

    /// <summary>Simple names in <paramref name="node"/> that the compiler looks up by scope: not after a dot, and not argument or member names.</summary>
    internal static IEnumerable<IdentifierNameSyntax> UnqualifiedNames(SyntaxNode node) => node.DescendantNodes(descendIntoTrivia: false).OfType<IdentifierNameSyntax>().Where(name => name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name != name,
        MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax => false,
        QualifiedNameSyntax qualified => qualified.Right != name,
        _ => true
    });

    internal readonly record struct ParameterUse(SyntaxNode Node, int Ordinal);

    /// <summary>The names in a declaration (outside its parameter list) that read one of its own parameters.</summary>
    internal static IEnumerable<ParameterUse> ParameterUses(SyntaxNode declaration, ISymbol member, SemanticModel model, CancellationToken token)
    {
        var list = ParameterListOf(declaration);
        foreach (var name in declaration.DescendantNodes(node => node != list && node is not DocumentationCommentTriviaSyntax).OfType<IdentifierNameSyntax>())
        {
            if (list is not null && list.Span.Contains(name.Span)) continue;
            if (model.GetSymbolInfo(name, token).Symbol is not IParameterSymbol parameter) continue;
            var owner = parameter.ContainingSymbol;
            if (owner is IMethodSymbol { AssociatedSymbol: IPropertySymbol property }) owner = property;
            if (owner is IMethodSymbol { PartialDefinitionPart: { } definition }) owner = definition;
            var expected = member is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } ? null : member;
            if (expected is not null && SymbolEqualityComparer.Default.Equals(owner.OriginalDefinition, expected.OriginalDefinition) && !parameter.IsImplicitlyDeclared)
                yield return new(name, parameter.Ordinal);
        }
    }

    // ------------------------------------------------------------------ Documentation comments

    private static DocumentationCommentTriviaSyntax? DocumentationOf(SyntaxNode node)
    {
        if (node is BaseCrefParameterListSyntax) return node.FirstAncestorOrSelf<DocumentationCommentTriviaSyntax>(ascendOutOfTrivia: false);
        return node.GetLeadingTrivia().Select(trivia => trivia.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().LastOrDefault();
    }

    /// <summary>The edits one document gets: nodes to replace, and documentation comments whose tags or crefs change.</summary>
    private sealed class DocumentEdit(Document document)
    {
        public Document Document { get; } = document;
        public Dictionary<SyntaxNode, Func<SyntaxNode, SyntaxNode, SyntaxNode>> Nodes { get; } = [];
        private readonly Dictionary<SyntaxTrivia, DocumentationEdit> _documentation = [];

        public DocumentationEdit Documentation(DocumentationCommentTriviaSyntax comment)
        {
            var trivia = comment.ParentTrivia;
            return _documentation.TryGetValue(trivia, out var edit) ? edit : _documentation[trivia] = new();
        }

        public SyntaxNode Apply(SyntaxNode root)
        {
            // Crefs name parameter types; param tags name parameters. Both are inside the comment's structure, so the comment is replaced whole.
            var trivia = _documentation.Keys.ToArray();
            return root.ReplaceSyntax(Nodes.Keys, (before, after) => Nodes[before](before, after), [], (_, after) => after,
                trivia, (before, after) => _documentation[before].Apply(before));
        }
    }

    private sealed class DocumentationEdit
    {
        public Plan? Parameters { get; set; }
        public List<Microsoft.CodeAnalysis.Text.TextSpan> Crefs { get; } = [];
        public Plan? CrefPlan { get; set; }

        public SyntaxTrivia Apply(SyntaxTrivia trivia)
        {
            if (trivia.GetStructure() is not DocumentationCommentTriviaSyntax comment) return trivia;
            var lists = comment.DescendantNodes().OfType<BaseCrefParameterListSyntax>().Where(list => Crefs.Contains(list.Span)).ToArray();
            if (lists.Length > 0 && CrefPlan is { } crefPlan)
                comment = comment.ReplaceNodes(lists, (_, list) => RewriteCref(list, crefPlan));
            if (Parameters is { } plan) comment = RewriteParamTags(comment, plan);
            return SyntaxFactory.Trivia(comment);
        }
    }

    private static BaseCrefParameterListSyntax RewriteCref(BaseCrefParameterListSyntax list, Plan plan)
    {
        var existing = list.Parameters;
        if (existing.Count != plan.OldNames.Count) return list;
        var items = plan.Parameters.Select(parameter => parameter.Original is int at ? existing[at]
            : CrefParameterFor(parameter.Type!)).ToArray();
        return list.WithParameters(Separate(items, existing.GetWithSeparators()));
    }

    /// <summary>A cref parameter for a type as code writes it: <c>List&lt;int&gt;</c> becomes <c>List{int}</c>.</summary>
    private static CrefParameterSyntax CrefParameterFor(string type)
    {
        var source = "/// <see cref=\"M(" + type.Trim().Replace('<', '{').Replace('>', '}') + ")\"/>\nclass C { }";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.Parse));
        return tree.GetRoot().DescendantNodes(descendIntoTrivia: true).OfType<CrefParameterSyntax>().FirstOrDefault()?.WithoutTrivia()
            ?? SyntaxFactory.CrefParameter(SyntaxFactory.ParseTypeName(type.Trim()));
    }

    /// <summary>Puts the param tags in the new order, renames them and their paramrefs, drops removed ones and adds empty ones for new parameters.</summary>
    private static DocumentationCommentTriviaSyntax RewriteParamTags(DocumentationCommentTriviaSyntax comment, Plan plan)
    {
        static string? TagName(XmlNodeSyntax node) => node switch
        {
            XmlElementSyntax element when element.StartTag.Name.LocalName.ValueText == "param" => element.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().FirstOrDefault()?.Identifier.Identifier.ValueText,
            XmlEmptyElementSyntax empty when empty.Name.LocalName.ValueText == "param" => empty.Attributes.OfType<XmlNameAttributeSyntax>().FirstOrDefault()?.Identifier.Identifier.ValueText,
            _ => null
        };
        var oldIndex = plan.OldNames.Select((name, index) => (name, index)).ToDictionary(pair => pair.name, pair => pair.index, StringComparer.Ordinal);
        // Rename every name="" first, on the original nodes, so that swapped names cannot be confused afterwards.
        var renames = comment.DescendantNodes().OfType<XmlNameAttributeSyntax>()
            .Where(attribute => oldIndex.TryGetValue(attribute.Identifier.Identifier.ValueText, out var at) && plan.Renamed.ContainsKey(at)).ToArray();
        var tags = comment.Content.Where(node => TagName(node) is { } name && oldIndex.ContainsKey(name)).ToDictionary(node => oldIndex[TagName(node)!]);
        var annotations = tags.ToDictionary(pair => pair.Key, _ => new SyntaxAnnotation());
        comment = comment.ReplaceNodes(tags.Values.Concat<SyntaxNode>(renames), (original, rewritten) =>
        {
            if (rewritten is XmlNameAttributeSyntax attribute)
                return attribute.WithIdentifier(SyntaxFactory.IdentifierName(plan.Renamed[oldIndex[attribute.Identifier.Identifier.ValueText]]).WithTriviaFrom(attribute.Identifier));
            var at = tags.First(pair => pair.Value == original).Key;
            return rewritten.WithAdditionalAnnotations(annotations[at]);
        });
        if (tags.Count == 0) return comment;
        var content = comment.Content.ToList();
        var slots = content.Select((node, index) => (node, index)).Where(pair => annotations.Values.Any(pair.node.HasAnnotation)).Select(pair => pair.index).ToArray();
        var wanted = new List<XmlNodeSyntax>();
        foreach (var parameter in plan.Parameters)
        {
            if (parameter.Original is int at)
            {
                if (annotations.TryGetValue(at, out var annotation)) wanted.Add(content.First(node => node.HasAnnotation(annotation)));
            }
            else wanted.Add(SyntaxFactory.XmlParamElement(parameter.Name));
        }
        var separator = slots[^1] > 0 && content[slots[^1] - 1] is XmlTextSyntax text && text.TextTokens.Any(SyntaxKind.XmlTextLiteralNewLineToken) ? text : null;
        var result = new List<XmlNodeSyntax>();
        var used = 0;
        var removeNextBreak = false;
        for (var index = 0; index < content.Count; index++)
        {
            var node = content[index];
            if (removeNextBreak && node is XmlTextSyntax next && IsLineBreak(next))
            {
                removeNextBreak = false;
                continue;
            }
            removeNextBreak = false;
            if (!slots.Contains(index))
            {
                result.Add(node);
                continue;
            }
            if (used < wanted.Count)
            {
                result.Add(wanted[used++]);
            }
            else
            {
                // A removed tag goes with the line break before it, or after it when it opens the comment.
                if (result.Count > 0 && result[^1] is XmlTextSyntax previous && IsLineBreak(previous)) result.RemoveAt(result.Count - 1);
                else removeNextBreak = true;
            }
            if (index == slots[^1])
                while (used < wanted.Count)
                {
                    result.Add(separator ?? SyntaxFactory.XmlText(" "));
                    result.Add(wanted[used++]);
                }
        }
        return comment.WithContent(SyntaxFactory.List(result));
    }

    private static bool IsLineBreak(XmlTextSyntax text) =>
        text.TextTokens.Any(SyntaxKind.XmlTextLiteralNewLineToken) && text.TextTokens.All(token => token.IsKind(SyntaxKind.XmlTextLiteralNewLineToken) || string.IsNullOrWhiteSpace(token.Text));

    // ------------------------------------------------------------------ Checks and messages

    private static string Where(SyntaxNode node)
    {
        var line = node.GetLocation().GetLineSpan();
        return $"{Path.GetFileName(line.Path)}({line.StartLinePosition.Line + 1})";
    }

    private static string Listed(IReadOnlyList<string> places) =>
        string.Join(", ", places.Take(ListedLimit)) + (places.Count > ListedLimit ? $" and {places.Count - ListedLimit} more" : "");

    /// <summary>Compiler errors the edit adds to the documents it changes, so the review shows what still needs doing.</summary>
    internal static async Task<IReadOnlyList<string>> NewErrorsAsync(Solution before, Solution after, IEnumerable<DocumentId> documents, CancellationToken token)
    {
        var added = new List<string>();
        foreach (var id in documents)
        {
            if (before.GetDocument(id) is not { } oldDocument || after.GetDocument(id) is not { } newDocument) continue;
            var oldModel = await oldDocument.GetSemanticModelAsync(token).ConfigureAwait(false);
            var newModel = await newDocument.GetSemanticModelAsync(token).ConfigureAwait(false);
            if (oldModel is null || newModel is null) continue;
            var existing = oldModel.GetDiagnostics(cancellationToken: token).Where(d => d.Severity == DiagnosticSeverity.Error).GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.Count());
            foreach (var group in newModel.GetDiagnostics(cancellationToken: token).Where(d => d.Severity == DiagnosticSeverity.Error).GroupBy(d => d.Id))
            {
                var extra = group.Count() - existing.GetValueOrDefault(group.Key);
                foreach (var diagnostic in group.Skip(group.Count() - Math.Max(0, extra)))
                    added.Add($"{Path.GetFileName(diagnostic.Location.GetLineSpan().Path)}({diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1}): {diagnostic.Id} {diagnostic.GetMessage()}");
            }
        }
        if (added.Count == 0) return [];
        return [$"After this change the compiler reports {added.Count} new error{(added.Count == 1 ? "" : "s")}: {Listed(added)}"];
    }
}

/// <summary>What Introduce parameter adds to a signature change: a value per call, and the expression the new parameter replaces.</summary>
internal sealed record SignatureExtension(Func<ChangeSignature.SiteArguments, SemanticModel, string?>? CallSiteValue, SyntaxNode? Replaced, SyntaxNode? Replacement);
