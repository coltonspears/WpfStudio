using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Where the symbol at the caret is used in its own file. Only the words that are spelled like it are looked up, so this stays quick
/// in a large file and needs no search of the solution. At a keyword, those that belong together with it are given instead.
/// </summary>
public sealed partial class WorkspaceEngine
{
    // A word that is written more often than this is not worth looking up at every move of the caret.
    private const int MaximumSymbolWords = 5_000;

    public async Task<SymbolUsesResult?> GetSymbolUsesAsync(DocumentPositionRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        ValidatePosition(request.Position, text.Length);
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) return null;
        if (NameAt(root, request.Position) is not { } name)
            return KeywordGroups.Around(root, request.Position) is { Count: > 1 } keywords ? new(request.Version, [.. keywords.Select(span => new SymbolUse(span.Start, span.Length, IsWrite: false))]) : null;
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return null;
        if (Named(model, name, cancellationToken) is not { } symbol) return null;

        var uses = new List<SymbolUse>();
        var code = text.ToString();
        var looked = 0;
        // An attribute's class is written without its ending, which finds the class itself as well.
        var word = symbol is INamedTypeSymbol && name.ValueText.EndsWith("Attribute", StringComparison.Ordinal) && name.ValueText.Length > "Attribute".Length
            ? name.ValueText[..^"Attribute".Length]
            : name.ValueText;
        for (var at = code.IndexOf(word, StringComparison.Ordinal); at >= 0 && looked < MaximumSymbolWords; at = code.IndexOf(word, at + word.Length, StringComparison.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (at > 0 && SyntaxFacts.IsIdentifierPartCharacter(code[at - 1])) continue;
            looked++;
            var token = root.FindToken(at, findInsideTrivia: true);
            if (!token.IsKind(SyntaxKind.IdentifierToken) || token.SpanStart > at || !SymbolEqualityComparer.Default.Equals(Named(model, token, cancellationToken), symbol)) continue;
            uses.Add(new(token.SpanStart, token.Span.Length, IsWritten(token)));
        }
        return uses.Count == 0 ? null : new(request.Version, uses);
    }

    private static readonly SymbolDisplayFormat QualifiedName = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType);

    public async Task<string?> GetQualifiedNameAsync(DocumentPositionRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) return null;
        ValidatePosition(request.Position, root.FullSpan.Length);
        if (NameAt(root, request.Position) is not { } name) return null;
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return null;
        var symbol = Named(model, name, cancellationToken);
        return symbol is null or IErrorTypeSymbol ? null : symbol.ToDisplayString(QualifiedName);
    }

    /// <summary>The name the caret is in, or right behind.</summary>
    private static SyntaxToken? NameAt(SyntaxNode root, int position)
    {
        var token = root.FindToken(position, findInsideTrivia: true);
        if (!token.IsKind(SyntaxKind.IdentifierToken) && position > 0) token = root.FindToken(position - 1, findInsideTrivia: true);
        return token.IsKind(SyntaxKind.IdentifierToken) && token.Span.Length > 0 && token.Span.IntersectsWith(position) ? token : null;
    }

    /// <summary>What a name stands for, as one symbol for everything that a reader takes for the same thing; null when it is no name of its own.</summary>
    private static ISymbol? Named(SemanticModel model, SyntaxToken token, CancellationToken cancellationToken)
    {
        if (token.Parent is not { } node || node is IdentifierNameSyntax { IsVar: true }) return null;
        var symbol = model.GetDeclaredSymbol(node, cancellationToken);
        if (symbol is null)
        {
            var info = model.GetSymbolInfo(node, cancellationToken);
            symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        }
        return symbol switch
        {
            null or IDiscardSymbol or INamespaceSymbol { IsGlobalNamespace: true } => null,
            IAliasSymbol alias => alias.Target,
            // A constructor is named after its type, and an extension method called on a value is the method itself.
            IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor } constructor => constructor.ContainingType.OriginalDefinition,
            IMethodSymbol method => FirstDeclared(method.ReducedFrom ?? method),
            IPropertySymbol property => FirstDeclared(property),
            IEventSymbol @event => FirstDeclared(@event),
            IParameterSymbol parameter => (ISymbol?)PropertyOf(parameter) ?? parameter.OriginalDefinition,
            _ => symbol.OriginalDefinition,
        };
    }

    /// <summary>An override is a use of what it overrides, and the two parts of a partial member are one.</summary>
    private static ISymbol FirstDeclared(ISymbol member)
    {
        var first = member.OriginalDefinition;
        while (true)
        {
            var above = first switch
            {
                IMethodSymbol method => method.PartialDefinitionPart ?? method.OverriddenMethod,
                IPropertySymbol property => property.PartialDefinitionPart ?? property.OverriddenProperty,
                IEventSymbol @event => @event.PartialDefinitionPart ?? (ISymbol?)@event.OverriddenEvent,
                _ => null,
            };
            if (above is null) return first;
            first = above.OriginalDefinition;
        }
    }

    /// <summary>A parameter of a record's own list also declares the property of that name.</summary>
    private static IPropertySymbol? PropertyOf(IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { IsRecord: true } record } constructor) return null;
        if (constructor.DeclaringSyntaxReferences is not [var declaration] || declaration.GetSyntax() is not TypeDeclarationSyntax) return null;
        return record.OriginalDefinition.GetMembers(parameter.Name).OfType<IPropertySymbol>().FirstOrDefault();
    }

    private static bool IsWritten(SyntaxToken token)
    {
        switch (token.Parent)
        {
            case VariableDeclaratorSyntax declarator:
                return declarator.Initializer is not null;
            case PropertyDeclarationSyntax property:
                return property.Initializer is not null;
            case SingleVariableDesignationSyntax or ForEachStatementSyntax:
                return true;
        }
        if (token.Parent is not ExpressionSyntax written) return false;
        // The name in 'this.total' or 'order?.Total' is written through the whole expression.
        while (written.Parent is MemberAccessExpressionSyntax access && access.Name == written) written = access;
        while (written.Parent is TupleExpressionSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax })
        {
            if (written.Parent is not ArgumentSyntax { Parent: TupleExpressionSyntax tuple }) break;
            written = tuple;
        }
        return written.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == written,
            PostfixUnaryExpressionSyntax postfix => postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression),
            PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression),
            ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword),
            _ => false,
        };
    }
}
