using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Everyday refactorings of one member, on the public Roslyn API: expression body and block body, invert if, and introduce
/// parameter (which goes through <see cref="ChangeSignature"/> to give every call the selected expression). Each refuses with a
/// reason rather than guess, and the caller reviews the result.
/// </summary>
public static class CSharpBodyRefactorings
{
    public static Task<SignatureChangeOutcome> ApplyAsync(Document document, string kind, int start, int length, string? name, CancellationToken token = default) => kind switch
    {
        BodyRefactoringKinds.ExpressionBody => BodyAsync(document, start, toExpression: true, token),
        BodyRefactoringKinds.BlockBody => BodyAsync(document, start, toExpression: false, token),
        BodyRefactoringKinds.InvertIf => InvertIfAsync(document, start, token),
        BodyRefactoringKinds.IntroduceParameter => IntroduceParameterAsync(document, start, length, name, token),
        _ => throw new ArgumentException("Unknown member refactoring.", nameof(kind))
    };

    // ------------------------------------------------------------------ Expression body and block body

    private static async Task<SignatureChangeOutcome> BodyAsync(Document document, int position, bool toExpression, CancellationToken token)
    {
        var (root, model) = await TreeAsync(document, token).ConfigureAwait(false);
        var at = root.FindToken(Math.Clamp(position, 0, Math.Max(0, root.FullSpan.End - 1)));
        foreach (var node in at.Parent?.AncestorsAndSelf() ?? [])
        {
            if (node is BaseTypeDeclarationSyntax or AnonymousFunctionExpressionSyntax) break;
            var replacement = toExpression ? ToExpressionBody(node, model, token) : ToBlockBody(node, model, token);
            if (replacement is null) continue;
            return await FormattedAsync(document, root.ReplaceNode(node, replacement.WithAdditionalAnnotations(Formatter.Annotation)), token).ConfigureAwait(false);
        }
        throw new InvalidOperationException(toExpression
            ? "Place the caret in a member or accessor whose body is a single return, expression or throw statement, without comments."
            : "Place the caret in a member or accessor that has an expression body (=>).");
    }

    /// <summary>Whether the body of <paramref name="node"/> gives back a value, so that its one statement is a return.</summary>
    private static bool? ReturnsValue(SyntaxNode node, SemanticModel model, CancellationToken token) => node switch
    {
        MethodDeclarationSyntax or LocalFunctionStatementSyntax => model.GetDeclaredSymbol(node, token) is IMethodSymbol method
            ? !method.ReturnsVoid && !(method.IsAsync && method.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" }) : null,
        OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => true,
        ConstructorDeclarationSyntax or DestructorDeclarationSyntax => false,
        AccessorDeclarationSyntax accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration) ? model.GetDeclaredSymbol(accessor, token) is IMethodSymbol { ReturnsVoid: false } : false,
        PropertyDeclarationSyntax or IndexerDeclarationSyntax => true,
        _ => null
    };

    private static SyntaxNode? ToExpressionBody(SyntaxNode node, SemanticModel model, CancellationToken token)
    {
        if (ReturnsValue(node, model, token) is not { } returnsValue) return null;
        switch (node)
        {
            case BaseMethodDeclarationSyntax { Body: { } body } method when Single(body, returnsValue) is { } expression:
                return method.WithBody(null).WithExpressionBody(Arrow(expression)).WithSemicolonToken(Semicolon(body));
            case LocalFunctionStatementSyntax { Body: { } body } local when Single(body, returnsValue) is { } expression:
                return local.WithBody(null).WithExpressionBody(Arrow(expression)).WithSemicolonToken(Semicolon(body));
            case AccessorDeclarationSyntax { Body: { } body } accessor when Single(body, returnsValue) is { } expression:
                return accessor.WithBody(null).WithExpressionBody(Arrow(expression)).WithSemicolonToken(Semicolon(body));
            case PropertyDeclarationSyntax { Initializer: null, AccessorList: { } accessors } property when OnlyGetter(accessors) is { } expression:
                return property.WithAccessorList(null).WithExpressionBody(Arrow(expression)).WithSemicolonToken(Semicolon(accessors));
            case IndexerDeclarationSyntax { AccessorList: { } accessors } indexer when OnlyGetter(accessors) is { } expression:
                return indexer.WithAccessorList(null).WithExpressionBody(Arrow(expression)).WithSemicolonToken(Semicolon(accessors));
        }
        return null;
    }

    /// <summary>The value of a property whose only accessor is a plain getter with one return statement.</summary>
    private static ExpressionSyntax? OnlyGetter(AccessorListSyntax accessors) =>
        accessors.Accessors is [{ AttributeLists.Count: 0, Modifiers.Count: 0, Body: { } body } getter] && getter.IsKind(SyntaxKind.GetAccessorDeclaration)
            && !HasComments(accessors) ? Single(body, returnsValue: true) : null;

    /// <summary>The expression a block of one return, expression or throw statement stands for; null when anything would be lost.</summary>
    private static ExpressionSyntax? Single(BlockSyntax body, bool returnsValue)
    {
        if (body.Statements.Count != 1 || HasComments(body)) return null;
        return body.Statements[0] switch
        {
            ReturnStatementSyntax { Expression: { } value } when returnsValue => value.WithoutTrivia(),
            ExpressionStatementSyntax statement when !returnsValue => statement.Expression.WithoutTrivia(),
            ThrowStatementSyntax { Expression: { } thrown } => SyntaxFactory.ThrowExpression(thrown.WithoutTrivia()),
            _ => null
        };
    }

    private static bool HasComments(SyntaxNode node) => node.DescendantTrivia(descendIntoTrivia: false).Any(trivia =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) || trivia.IsDirective
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));

    private static ArrowExpressionClauseSyntax Arrow(ExpressionSyntax expression) => SyntaxFactory.ArrowExpressionClause(expression);

    /// <summary>The semicolon that ends an expression body, keeping the line break that followed the closing brace.</summary>
    private static SyntaxToken Semicolon(SyntaxNode replaced) => SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(replaced.GetTrailingTrivia());

    private static SyntaxNode? ToBlockBody(SyntaxNode node, SemanticModel model, CancellationToken token)
    {
        if (ReturnsValue(node, model, token) is not { } returnsValue) return null;
        switch (node)
        {
            case BaseMethodDeclarationSyntax { ExpressionBody: { } arrow } method:
                return method.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Block(arrow, returnsValue, method.SemicolonToken));
            case LocalFunctionStatementSyntax { ExpressionBody: { } arrow } local:
                return local.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Block(arrow, returnsValue, local.SemicolonToken));
            case AccessorDeclarationSyntax { ExpressionBody: { } arrow } accessor:
                return accessor.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Block(arrow, returnsValue, accessor.SemicolonToken));
            case PropertyDeclarationSyntax { ExpressionBody: { } arrow } property:
                return property.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(arrow, property.SemicolonToken));
            case IndexerDeclarationSyntax { ExpressionBody: { } arrow } indexer:
                return indexer.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(arrow, indexer.SemicolonToken));
        }
        return null;
    }

    private static BlockSyntax Block(ArrowExpressionClauseSyntax arrow, bool returnsValue, SyntaxToken semicolon)
    {
        var expression = arrow.Expression.WithoutTrivia();
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax thrown => SyntaxFactory.ThrowStatement(thrown.Expression),
            _ when returnsValue => SyntaxFactory.ReturnStatement(expression),
            _ => SyntaxFactory.ExpressionStatement(expression)
        };
        var block = SyntaxFactory.Block(statement);
        return block.WithCloseBraceToken(block.CloseBraceToken.WithTrailingTrivia(semicolon.TrailingTrivia));
    }

    private static AccessorListSyntax Getter(ArrowExpressionClauseSyntax arrow, SyntaxToken semicolon)
    {
        var list = SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, Block(arrow, true, default))));
        return list.WithCloseBraceToken(list.CloseBraceToken.WithTrailingTrivia(semicolon.TrailingTrivia));
    }

    // ------------------------------------------------------------------ Invert if

    private static async Task<SignatureChangeOutcome> InvertIfAsync(Document document, int position, CancellationToken token)
    {
        var (root, model) = await TreeAsync(document, token).ConfigureAwait(false);
        var at = root.FindToken(Math.Clamp(position, 0, Math.Max(0, root.FullSpan.End - 1)));
        var statement = at.Parent?.AncestorsAndSelf().OfType<IfStatementSyntax>().FirstOrDefault(candidate => position >= candidate.SpanStart && position <= candidate.CloseParenToken.Span.End)
            ?? at.Parent?.AncestorsAndSelf().OfType<IfStatementSyntax>().FirstOrDefault()
            ?? throw new InvalidOperationException("Place the caret on an if statement.");
        if (statement.ContainsDirectives) throw new InvalidOperationException("This if statement contains preprocessor directives; invert it by hand.");
        var condition = Negate(statement.Condition, model, token);
        if (statement.Else is { } otherwise)
        {
            if (otherwise.Statement is IfStatementSyntax) throw new InvalidOperationException("This if continues with else if. Invert the last if of the chain, or rewrite the chain by hand.");
            var inverted = statement.WithCondition(condition)
                .WithStatement(otherwise.Statement.WithTriviaFrom(statement.Statement))
                .WithElse(otherwise.WithStatement(statement.Statement.WithTriviaFrom(otherwise.Statement)));
            return await FormattedAsync(document, root.ReplaceNode(statement, inverted.WithAdditionalAnnotations(Formatter.Annotation)), token).ConfigureAwait(false);
        }
        if (statement.Parent is not BlockSyntax block) throw new InvalidOperationException("Invert if needs an else, or an if that is a statement of a block.");
        var exit = ExitOf(block, model, token)
            ?? throw new InvalidOperationException("Invert if works on an if with else, or on an if in a loop's body or at the end of a method that returns nothing.");
        var index = block.Statements.IndexOf(statement);
        var after = block.Statements.Skip(index + 1).ToArray();
        var body = statement.Statement is BlockSyntax inner ? inner.Statements.ToArray() : [statement.Statement];
        List<StatementSyntax> replaced;
        if (after.Length == 0)
        {
            // if (c) { body }  at the end  ->  if (!c) return; body
            if (body.Length == 0) throw new InvalidOperationException("The if has nothing in it.");
            var guard = statement.WithCondition(condition).WithStatement(exit.WithLeadingTrivia(SyntaxFactory.Space));
            replaced = [guard, .. body];
        }
        else if (body is [var only] && IsExit(only, exit))
        {
            // if (c) return;  rest  ->  if (!c) { rest }
            var nested = statement.WithCondition(condition).WithStatement(SyntaxFactory.Block(after));
            replaced = [nested];
        }
        else throw new InvalidOperationException("Invert if works on an if with else, on an if at the end of the block, or on an if whose body only leaves the block.");
        var statements = block.Statements.Take(index).Concat(replaced.Select(item => item.WithAdditionalAnnotations(Formatter.Annotation)));
        var newBlock = block.WithStatements(SyntaxFactory.List(statements));
        return await FormattedAsync(document, root.ReplaceNode(block, newBlock), token).ConfigureAwait(false);
    }

    /// <summary>
    /// The statement that leaves <paramref name="block"/> the way running off its end does: <c>continue</c> in a loop's body,
    /// <c>return</c> in the body of a member or function that returns nothing. Null for any other block.
    /// </summary>
    private static StatementSyntax? ExitOf(BlockSyntax block, SemanticModel model, CancellationToken token)
    {
        switch (block.Parent)
        {
            case ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax:
                return SyntaxFactory.ContinueStatement();
            case BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax:
                return ReturnsValue(block.Parent, model, token) == false ? SyntaxFactory.ReturnStatement() : null;
            case AnonymousFunctionExpressionSyntax lambda:
                return model.GetSymbolInfo(lambda, token).Symbol is IMethodSymbol { ReturnsVoid: true } || model.GetSymbolInfo(lambda, token).Symbol is IMethodSymbol { IsAsync: true, ReturnType: INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" } }
                    ? SyntaxFactory.ReturnStatement() : null;
        }
        return null;
    }

    private static bool IsExit(StatementSyntax statement, StatementSyntax exit) => statement switch
    {
        ReturnStatementSyntax { Expression: null } => exit is ReturnStatementSyntax,
        ContinueStatementSyntax => exit is ContinueStatementSyntax,
        BlockSyntax { Statements: [var only] } => IsExit(only, exit),
        _ => false
    };

    /// <summary>The logical negation of <paramref name="condition"/>, written the way a person would: <c>a != b</c>, <c>x is not null</c>, De Morgan.</summary>
    internal static ExpressionSyntax Negate(ExpressionSyntax condition, SemanticModel model, CancellationToken token)
    {
        // The model answers only for nodes of its own tree, so the original nodes are read and trivia is dropped at the end.
        var negated = NegateCore(condition, model, token);
        return (negated is ParenthesizedExpressionSyntax { Expression: var inner } ? inner : negated).WithoutTrivia();
    }

    private static ExpressionSyntax NegateCore(ExpressionSyntax expression, SemanticModel model, CancellationToken token)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Wrap(NegateCore(parenthesized.Expression, model, token));
            case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.LogicalNotExpression):
                return unary.Operand is ParenthesizedExpressionSyntax { Expression: var inner } ? Wrap(inner) : unary.Operand;
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.TrueLiteralExpression):
                return SyntaxFactory.LiteralExpression(SyntaxKind.FalseLiteralExpression);
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.FalseLiteralExpression):
                return SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression);
            case BinaryExpressionSyntax binary:
                var flipped = binary.Kind() switch
                {
                    SyntaxKind.EqualsExpression => SyntaxKind.ExclamationEqualsToken,
                    SyntaxKind.NotEqualsExpression => SyntaxKind.EqualsEqualsToken,
                    // NaN compares false every way, so < and >= are not each other's negation for floating point.
                    SyntaxKind.LessThanExpression when Ordered(binary, model, token) => SyntaxKind.GreaterThanEqualsToken,
                    SyntaxKind.LessThanOrEqualExpression when Ordered(binary, model, token) => SyntaxKind.GreaterThanToken,
                    SyntaxKind.GreaterThanExpression when Ordered(binary, model, token) => SyntaxKind.LessThanEqualsToken,
                    SyntaxKind.GreaterThanOrEqualExpression when Ordered(binary, model, token) => SyntaxKind.LessThanToken,
                    _ => SyntaxKind.None
                };
                // A user-defined == or != need not be the other's negation, so those are negated as a whole.
                // Tuple equality compares element by element with each element's own operators, which may be user-defined too.
                if (flipped != SyntaxKind.None && (model.GetSymbolInfo(binary, token).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator }
                    || model.GetOperation(binary, token) is Microsoft.CodeAnalysis.Operations.ITupleBinaryOperation))
                    flipped = SyntaxKind.None;
                if (flipped != SyntaxKind.None)
                    return SyntaxFactory.BinaryExpression(SyntaxFacts.GetBinaryExpression(flipped), binary.Left, SyntaxFactory.Token(flipped).WithTriviaFrom(binary.OperatorToken), binary.Right);
                if (binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression))
                {
                    var and = binary.IsKind(SyntaxKind.LogicalOrExpression);
                    var left = Operand(NegateCore(binary.Left, model, token), and);
                    var right = Operand(NegateCore(binary.Right, model, token), and);
                    var kind = and ? SyntaxKind.AmpersandAmpersandToken : SyntaxKind.BarBarToken;
                    return Wrap(SyntaxFactory.BinaryExpression(and ? SyntaxKind.LogicalAndExpression : SyntaxKind.LogicalOrExpression, left, SyntaxFactory.Token(kind).WithTriviaFrom(binary.OperatorToken), right));
                }
                break;
            case IsPatternExpressionSyntax pattern when !pattern.Pattern.DescendantNodesAndSelf().OfType<VariableDesignationSyntax>().Any(designation => designation is not DiscardDesignationSyntax):
            {
                // not binds tighter than and and or: not 1 or 2 is (not 1) or 2, so a combined pattern is parenthesized first.
                if (pattern.Pattern is UnaryPatternSyntax { OperatorToken.RawKind: (int)SyntaxKind.NotKeyword } not)
                    return pattern.WithPattern(not.Pattern is ParenthesizedPatternSyntax { Pattern: var unwrapped } ? unwrapped : not.Pattern);
                var negand = pattern.Pattern is BinaryPatternSyntax ? SyntaxFactory.ParenthesizedPattern(pattern.Pattern.WithoutTrivia()) : pattern.Pattern;
                return pattern.WithPattern(SyntaxFactory.UnaryPattern(SyntaxFactory.Token(SyntaxKind.NotKeyword).WithTrailingTrivia(SyntaxFactory.Space), negand));
            }
        }
        if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression } isType && ((CSharpParseOptions)expression.SyntaxTree.Options).LanguageVersion >= LanguageVersion.CSharp9)
            return SyntaxFactory.IsPatternExpression(isType.Left, SyntaxFactory.UnaryPattern(SyntaxFactory.Token(SyntaxKind.NotKeyword).WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.TypePattern((TypeSyntax)isType.Right)));
        var operand = expression is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
            or LiteralExpressionSyntax or ThisExpressionSyntax or ConditionalAccessExpressionSyntax or ParenthesizedExpressionSyntax ? expression : SyntaxFactory.ParenthesizedExpression(expression);
        return SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, operand);
    }

    private static bool Ordered(BinaryExpressionSyntax binary, SemanticModel model, CancellationToken token)
    {
        static bool Integral(ITypeSymbol? type) => type is { TypeKind: TypeKind.Enum } || type?.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
            or SpecialType.System_UInt64 or SpecialType.System_Char or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Decimal;
        return Integral(model.GetTypeInfo(binary.Left, token).ConvertedType) && Integral(model.GetTypeInfo(binary.Right, token).ConvertedType);
    }

    private static ExpressionSyntax Wrap(ExpressionSyntax expression) => expression is BinaryExpressionSyntax or ConditionalExpressionSyntax or IsPatternExpressionSyntax
        ? SyntaxFactory.ParenthesizedExpression(expression) : expression;

    /// <summary>An operand of a new <c>&amp;&amp;</c> (<paramref name="and"/>) or <c>||</c>: parenthesized only when its own operator binds less tightly.</summary>
    private static ExpressionSyntax Operand(ExpressionSyntax expression, bool and)
    {
        var inner = expression is ParenthesizedExpressionSyntax { Expression: var unwrapped } ? unwrapped : expression;
        var needsParentheses = inner switch
        {
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.LogicalOrExpression) => and,
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.CoalesceExpression) => true,
            ConditionalExpressionSyntax or AssignmentExpressionSyntax or LambdaExpressionSyntax => true,
            _ => false
        };
        return needsParentheses ? SyntaxFactory.ParenthesizedExpression(inner) : inner;
    }

    // ------------------------------------------------------------------ Introduce parameter

    private static async Task<SignatureChangeOutcome> IntroduceParameterAsync(Document document, int start, int length, string? name, CancellationToken token)
    {
        var (root, model) = await TreeAsync(document, token).ConfigureAwait(false);
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        if (length <= 0) throw new InvalidOperationException("Select the expression that should become a parameter.");
        start = Math.Clamp(start, 0, text.Length);
        var end = Math.Clamp(start + length, start, text.Length);
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        var span = Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, end);
        var expression = root.FindNode(span, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault(candidate => candidate.Span == span)
            ?? throw new InvalidOperationException("Select a whole expression, such as a value, a call or a calculation.");
        var declaration = expression.Ancestors().FirstOrDefault(node => node is MethodDeclarationSyntax or ConstructorDeclarationSyntax or LocalFunctionStatementSyntax)
            ?? throw new InvalidOperationException("Select an expression inside a method, constructor or local function.");
        var bodies = declaration switch
        {
            MethodDeclarationSyntax method => [method.Body, method.ExpressionBody],
            ConstructorDeclarationSyntax constructor => [constructor.Body, constructor.ExpressionBody, constructor.Initializer],
            LocalFunctionStatementSyntax local => new SyntaxNode?[] { local.Body, local.ExpressionBody },
            _ => []
        };
        if (!bodies.Any(body => body is not null && body.Span.Contains(expression.Span)))
            throw new InvalidOperationException("Select an expression inside the body of a method, constructor or local function.");
        if (model.GetDeclaredSymbol(declaration, token) is not IMethodSymbol owner) throw new InvalidOperationException("The C# semantic model is unavailable.");
        if (IsWritten(expression)) throw new InvalidOperationException("The selection is written to. Select a value instead.");
        if (expression.DescendantNodesAndSelf().Any(node => node is AwaitExpressionSyntax or DeclarationExpressionSyntax or StackAllocArrayCreationExpressionSyntax
            or ImplicitStackAllocArrayCreationExpressionSyntax or ThrowExpressionSyntax or DeclarationPatternSyntax or VarPatternSyntax or RefExpressionSyntax))
            throw new InvalidOperationException("The selection awaits, throws or declares a variable, so its callers cannot compute it for this method.");
        var info = model.GetTypeInfo(expression, token);
        var type = info.Type ?? info.ConvertedType;
        if (type is null || type.TypeKind == TypeKind.Error || type.IsAnonymousType || type.IsRefLikeType || type.SpecialType == SpecialType.System_Void)
            throw new InvalidOperationException("The selection has no type that a parameter can have.");

        // What the expression reads: parameters of this method are replaced by each call's arguments; anything else local is refused.
        var parameters = new List<(IdentifierNameSyntax Name, IParameterSymbol Parameter)>();
        var readsThis = false;
        foreach (var node in expression.DescendantNodesAndSelf())
        {
            if (node is ThisExpressionSyntax or BaseExpressionSyntax)
            {
                readsThis = true;
                continue;
            }
            if (node is not SimpleNameSyntax simple) continue;
            var symbol = model.GetSymbolInfo(simple, token).Symbol;
            switch (symbol)
            {
                case ILocalSymbol or IRangeVariableSymbol:
                    throw new InvalidOperationException($"The selection uses the local '{simple.Identifier.ValueText}', which the callers do not have.");
                case IMethodSymbol { MethodKind: MethodKind.LocalFunction }:
                    throw new InvalidOperationException($"The selection calls the local function '{simple.Identifier.ValueText}', which the callers do not have.");
                case IParameterSymbol parameter when SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, owner) && simple is IdentifierNameSyntax identifier:
                    if (parameter.RefKind != RefKind.None || parameter.IsParams)
                        throw new InvalidOperationException($"The selection uses '{parameter.Name}', a {(parameter.IsParams ? "params" : "ref, in or out")} parameter that a call cannot simply pass on.");
                    parameters.Add((identifier, parameter));
                    break;
                case IParameterSymbol other:
                    throw new InvalidOperationException($"The selection uses '{other.Name}', a parameter of a lambda or of the enclosing method.");
                case { IsStatic: false, Kind: SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event } member when member.ContainingType is not null && !IsQualified(simple):
                    readsThis = true;
                    break;
            }
        }
        if (readsThis && owner.MethodKind == MethodKind.Constructor)
            throw new InvalidOperationException("The selection reads this object's members, which a constructor's callers do not have yet.");
        // A parameter the body changes no longer holds what the call passed by the time the selection reads it.
        foreach (var body in bodies.OfType<SyntaxNode>().Where(body => body is not ConstructorInitializerSyntax))
        {
            var flow = body switch
            {
                BlockSyntax block => model.AnalyzeDataFlow(block),
                ArrowExpressionClauseSyntax arrow => model.AnalyzeDataFlow(arrow.Expression),
                _ => null
            };
            if (flow is not { Succeeded: true }) throw new InvalidOperationException($"The C# compiler could not tell what {owner.Name} changes.");
            if (parameters.FirstOrDefault(used => flow.WrittenInside.Contains(used.Parameter, SymbolEqualityComparer.Default)) is { Parameter: { } written })
                throw new InvalidOperationException($"{owner.Name} changes '{written.Name}' itself, so the value a call passes is not what the selection reads.");
        }
        // Names the selection uses besides the parameters, with what they mean here; each call must see the same.
        var parameterNames = parameters.Select(used => used.Name).ToHashSet();
        var freeNames = expression.DescendantNodesAndSelf().OfType<SimpleNameSyntax>()
            .Where(simple => simple is not IdentifierNameSyntax identifier || !parameterNames.Contains(identifier))
            .Where(simple => !IsQualified(simple) && simple.Parent is not NameColonSyntax)
            .Select(simple => (Name: simple, Symbol: model.GetSymbolInfo(simple, token).Symbol ?? model.GetTypeInfo(simple, token).Type as ISymbol))
            .Where(pair => pair.Symbol is not null).ToArray();
        var constant = model.GetConstantValue(expression, token).HasValue;
        var warnings = new List<string>();
        // Parameters the body never changes and constants read the same anywhere; fields, properties and calls may not.
        var readsState = freeNames.Any(pair => pair.Symbol is IFieldSymbol { IsConst: false } or IPropertySymbol or IMethodSymbol or IEventSymbol) || readsThis;
        if (!constant && (ChangeSignature.HasSideEffects(expression) || readsState && MovesOutOfItsPlace(expression, declaration)))
            warnings.Add($"The selected expression now runs once at each call, before {owner.Name} starts, instead of where it was written. Check that nothing it calls or reads depends on that.");

        var target = await ChangeSignature.ResolveAsync(document, ChangeSignature.ParameterListOf(declaration)!.SpanStart, token).ConfigureAwait(false);
        var family = await ChangeSignature.FamilyAsync(target, document.Project.Solution, token).ConfigureAwait(false);
        if (family.Length > 1) throw new InvalidOperationException($"{owner.Name} overrides, implements or is overridden by other members; introduce the parameter with Change signature instead.");

        var suggested = name is null;
        name ??= SuggestName(expression, type);
        var taken = owner.Parameters.Select(parameter => parameter.Name).Concat(declaration.DescendantNodes().Select(node => node switch
        {
            VariableDeclaratorSyntax variable => variable.Identifier.ValueText,
            SingleVariableDesignationSyntax designation => designation.Identifier.ValueText,
            ParameterSyntax parameter => parameter.Identifier.ValueText,
            ForEachStatementSyntax loop => loop.Identifier.ValueText,
            CatchDeclarationSyntax caught => caught.Identifier.ValueText,
            _ => null
        }).OfType<string>()).ToHashSet(StringComparer.Ordinal);
        // Also a name the body reads, such as a field: the new parameter would hide it.
        taken.UnionWith(ChangeSignature.UnqualifiedNames(declaration).Select(identifier => identifier.Identifier.ValueText));
        if (suggested)
            for (var (stem, number) = (name, 2); taken.Contains(name); number++) name = stem + number;
        if (taken.Contains(name.TrimStart('@')))
            throw new InvalidOperationException($"'{name}' is already used in {owner.Name}. Choose another name.");

        var list = ChangeSignature.ParameterListOf(declaration)!.Parameters;
        var insertAt = list.IndexOf(parameter => parameter.Default is not null || parameter.Modifiers.Any(SyntaxKind.ParamsKeyword));
        if (insertAt < 0) insertAt = list.Count;
        var typeName = type.ToMinimalDisplayString(model, declaration.SpanStart);
        var edits = list.Select((parameter, index) => new ChangeSignatureParameterEdit(index, parameter.Identifier.ValueText)).ToList();
        edits.Insert(insertAt, new(null, name, typeName, CallSiteValue: expression.WithoutTrivia().ToString()));
        string Value(ChangeSignature.SiteArguments site, SemanticModel siteModel)
        {
            if (readsThis) RequireSameObject(site, siteModel, owner);
            var position = site.Call.Node.SpanStart;
            // The new argument is evaluated after, or between, the call's own arguments: any of them that does something could change what it reads.
            if (!constant && site.Arguments.FirstOrDefault(ChangeSignature.HasSideEffects) is { } busy)
                throw new InvalidOperationException($"A call passes '{busy.WithoutTrivia()}', which does something before the new argument would be computed. Introduce the parameter by hand there");
            foreach (var (name, symbol) in freeNames) RequireSameMeaning(name, symbol!, siteModel, position);
            var replacements = new Dictionary<SyntaxNode, SyntaxNode>();
            foreach (var (identifier, parameter) in parameters)
            {
                ExpressionSyntax value;
                if (site.ByParameter.TryGetValue(parameter.Ordinal, out var given) && given is [var index] && site.Arguments[index] is ArgumentSyntax argument)
                {
                    value = argument.Expression.WithoutTrivia();
                    // The argument is computed again for the new one: that must give the same value and do nothing.
                    if (!ReadsOnly(argument.Expression, siteModel, token))
                        throw new InvalidOperationException($"A call passes '{value}' as '{parameter.Name}', and the new argument would compute it a second time. Introduce the parameter by hand there");
                }
                else if (parameter.HasExplicitDefaultValue && list[parameter.Ordinal].Default is { } defaultValue)
                {
                    value = defaultValue.Value.WithoutTrivia();
                    foreach (var simple in defaultValue.Value.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Where(simple => !IsQualified(simple)))
                        if (model.GetSymbolInfo(simple, token).Symbol is { } meant) RequireSameMeaning(simple, meant, siteModel, position);
                }
                else throw new InvalidOperationException($"A call does not pass '{parameter.Name}' as a single value.");
                replacements[identifier] = Simple(value) ? value : SyntaxFactory.ParenthesizedExpression(value);
            }
            return expression.ReplaceNodes(replacements.Keys, (original, _) => replacements[original].WithTriviaFrom(original)).WithoutTrivia().ToString();
        }
        var extension = new SignatureExtension(Value, expression, SyntaxFactory.IdentifierName(name));
        var outcome = await ChangeSignature.ApplyAsync(document, ChangeSignature.ParameterListOf(declaration)!.SpanStart, edits, extension, token).ConfigureAwait(false);
        return warnings.Count == 0 ? outcome : outcome with { Warnings = [.. warnings, .. outcome.Warnings] };
    }

    /// <summary>A name of the selection must mean the same at a call, where the new argument is written, as in the method.</summary>
    private static void RequireSameMeaning(SimpleNameSyntax name, ISymbol meant, SemanticModel siteModel, int position)
    {
        var probe = SyntaxFactory.ParseExpression(name.WithoutTrivia().ToString());
        var there = siteModel.GetSpeculativeSymbolInfo(position, probe, SpeculativeBindingOption.BindAsExpression);
        if (there.Symbol is null && there.CandidateSymbols.IsEmpty && probe is TypeSyntax type)
            there = siteModel.GetSpeculativeSymbolInfo(position, type, SpeculativeBindingOption.BindAsTypeOrNamespace);
        bool Same(ISymbol? candidate) => candidate is not null && (SymbolEqualityComparer.Default.Equals(candidate, meant)
            || SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, meant.OriginalDefinition));
        if (!Same(there.Symbol) && !there.CandidateSymbols.Any(Same))
        {
            var line = siteModel.SyntaxTree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0));
            throw new InvalidOperationException($"'{name.Identifier.ValueText}' means something else, or nothing, at the call in {Path.GetFileName(line.Path)} line {line.StartLinePosition.Line + 1}. Introduce the parameter by hand there");
        }
    }

    /// <summary>
    /// A call's argument that can be written a second time without changing anything: a constant, a local, a parameter, <c>this</c>,
    /// or fields and properties of those.
    /// </summary>
    private static bool ReadsOnly(ExpressionSyntax value, SemanticModel model, CancellationToken token)
    {
        if (model.GetConstantValue(value, token).HasValue) return true;
        return value switch
        {
            ParenthesizedExpressionSyntax parenthesized => ReadsOnly(parenthesized.Expression, model, token),
            ThisExpressionSyntax or BaseExpressionSyntax => true,
            IdentifierNameSyntax name => model.GetSymbolInfo(name, token).Symbol is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol { Parameters.IsEmpty: true },
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access =>
                model.GetSymbolInfo(access, token).Symbol is IFieldSymbol or IPropertySymbol { Parameters.IsEmpty: true }
                && (access.Expression is TypeSyntax && model.GetSymbolInfo(access.Expression, token).Symbol is INamedTypeSymbol || ReadsOnly(access.Expression, model, token)),
            _ => false
        };
    }

    /// <summary>The selection stands where it may run several times or not at all (a loop, a lambda, a branch), or after the body has begun.</summary>
    private static bool MovesOutOfItsPlace(ExpressionSyntax expression, SyntaxNode declaration)
    {
        if (expression.Ancestors().TakeWhile(node => node != declaration).Any(node =>
                node is StatementSyntax and not BlockSyntax and not ReturnStatementSyntax and not ExpressionStatementSyntax and not LocalDeclarationStatementSyntax
                || node is AnonymousFunctionExpressionSyntax or ConditionalExpressionSyntax or SwitchExpressionSyntax or ConditionalAccessExpressionSyntax
                || node is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression or (int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.CoalesceExpression }))
            return true;
        return expression.Ancestors().OfType<StatementSyntax>().LastOrDefault(statement => statement.Parent is BlockSyntax { Parent: var owner } && owner == declaration) is { Parent: BlockSyntax body } top
            && body.Statements.IndexOf(top) > 0;
    }

    private static void RequireSameObject(ChangeSignature.SiteArguments site, SemanticModel model, IMethodSymbol owner)
    {
        var unqualified = site.Call.Node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax or GenericNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } };
        var caller = model.GetEnclosingSymbol(site.Call.Node.SpanStart);
        var sameType = caller is { IsStatic: false } && SymbolEqualityComparer.Default.Equals(caller.ContainingType?.OriginalDefinition, owner.ContainingType?.OriginalDefinition);
        if (!unqualified || !sameType)
            throw new InvalidOperationException("The selection reads this object's members, but a call passes another object or none");
    }

    private static bool IsQualified(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name == name,
        MemberBindingExpressionSyntax => true,
        QualifiedNameSyntax qualified => qualified.Right == name,
        NameColonSyntax or NameEqualsSyntax => true,
        _ => false
    };

    private static bool IsWritten(ExpressionSyntax expression) => expression.Parent switch
    {
        AssignmentExpressionSyntax assignment => assignment.Left == expression,
        ArgumentSyntax argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None),
        PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax => expression.Parent.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression
            or SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression,
        RefExpressionSyntax => true,
        _ => false
    };

    private static bool Simple(ExpressionSyntax expression) => expression is IdentifierNameSyntax or LiteralExpressionSyntax or MemberAccessExpressionSyntax
        or InvocationExpressionSyntax or ElementAccessExpressionSyntax or ThisExpressionSyntax or ParenthesizedExpressionSyntax or BaseObjectCreationExpressionSyntax;

    /// <summary>A parameter name from what the expression reads, such as <c>timeout</c> for <c>Settings.Timeout</c>, else from its type.</summary>
    internal static string SuggestName(ExpressionSyntax expression, ITypeSymbol type)
    {
        var word = expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.Identifier.ValueText,
            InvocationExpressionSyntax { Expression: IdentifierNameSyntax identifier } => identifier.Identifier.ValueText,
            _ => null
        };
        if (word is not null && word.StartsWith("Get", StringComparison.Ordinal) && word.Length > 3 && char.IsUpper(word[3])) word = word[3..];
        word ??= type.SpecialType switch
        {
            SpecialType.System_String => "text",
            SpecialType.System_Boolean => "enabled",
            SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal => "value",
            _ => type is IArrayTypeSymbol ? "items" : type.Name
        };
        var name = word.Length == 0 ? "value" : char.ToLowerInvariant(word[0]) + word[1..];
        return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || !SyntaxFacts.IsValidIdentifier(name) ? "value" : name;
    }

    // ------------------------------------------------------------------ Shared

    private static async Task<(SyntaxNode Root, SemanticModel Model)> TreeAsync(Document document, CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false) as CompilationUnitSyntax ?? throw new InvalidOperationException("Open a C# source document first.");
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false) ?? throw new InvalidOperationException("The C# semantic model is unavailable.");
        return (root, model);
    }

    private static async Task<SignatureChangeOutcome> FormattedAsync(Document document, SyntaxNode root, CancellationToken token)
    {
        var formatted = await Formatter.FormatAsync(document.WithSyntaxRoot(root), Formatter.Annotation, cancellationToken: token).ConfigureAwait(false);
        var changed = formatted.Project.Solution;
        return new(changed, await ChangeSignature.NewErrorsAsync(document.Project.Solution, changed, [document.Id], token).ConfigureAwait(false));
    }
}
