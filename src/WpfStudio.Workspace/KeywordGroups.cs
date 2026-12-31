using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace;

/// <summary>
/// The keywords that belong together with the one at the caret: the ways out of a method, a loop with what leaves it or starts its next
/// round, the branches of an if, a switch or a try, an async method with its awaits, and the directives of one #if or #region.
/// </summary>
internal static class KeywordGroups
{
    /// <summary>The group in the order it is written; empty where the caret is at no such keyword.</summary>
    public static IReadOnlyList<TextSpan> Around(SyntaxNode root, int position)
    {
        var token = root.FindToken(position, findInsideTrivia: true);
        if (!Touches(token, position) && position > 0) token = root.FindToken(position - 1, findInsideTrivia: true);
        if (!Touches(token, position) || token.Parent is not { } node) return [];
        var spans = node.FirstAncestorOrSelf<DirectiveTriviaSyntax>() is { } directive ? Directives(directive) : token.Kind() switch
        {
            SyntaxKind.ReturnKeyword or SyntaxKind.ThrowKeyword or SyntaxKind.YieldKeyword => WaysOut(node),
            SyntaxKind.AsyncKeyword or SyntaxKind.AwaitKeyword => Awaits(node),
            SyntaxKind.IfKeyword or SyntaxKind.ElseKeyword => Branches(node),
            SyntaxKind.TryKeyword or SyntaxKind.CatchKeyword or SyntaxKind.FinallyKeyword => Handlers(node),
            SyntaxKind.ForKeyword or SyntaxKind.ForEachKeyword or SyntaxKind.WhileKeyword or SyntaxKind.DoKeyword when Loop(node) is { } loop => Rounds(loop),
            SyntaxKind.SwitchKeyword or SyntaxKind.CaseKeyword or SyntaxKind.DefaultKeyword when node is SwitchStatementSyntax or SwitchLabelSyntax && node.FirstAncestorOrSelf<SwitchStatementSyntax>() is { } choice => Cases(choice),
            SyntaxKind.BreakKeyword or SyntaxKind.ContinueKeyword => Left(node) switch
            {
                SwitchStatementSyntax choice => Cases(choice),
                StatementSyntax loop => Rounds(loop),
                _ => [],
            },
            _ => [],
        };
        return [.. spans.Where(span => span.Length > 0).Distinct().OrderBy(span => span.Start)];
    }

    private static bool Touches(SyntaxToken token, int position) =>
        token.Span.Length > 0 && token.Span.IntersectsWith(position) && (SyntaxFacts.IsKeywordKind(token.Kind()) || token.IsKind(SyntaxKind.HashToken));

    private static IEnumerable<TextSpan> WaysOut(SyntaxNode node)
    {
        if (Function(node) is not { } function) yield break;
        foreach (var inside in Own(function))
        {
            switch (inside)
            {
                case ReturnStatementSyntax @return:
                    yield return @return.ReturnKeyword.Span;
                    break;
                case YieldStatementSyntax @yield:
                    yield return TextSpan.FromBounds(@yield.YieldKeyword.SpanStart, @yield.ReturnOrBreakKeyword.Span.End);
                    break;
                case ThrowStatementSyntax @throw:
                    yield return @throw.ThrowKeyword.Span;
                    break;
                case ThrowExpressionSyntax @throw:
                    yield return @throw.ThrowKeyword.Span;
                    break;
            }
        }
    }

    private static IEnumerable<TextSpan> Awaits(SyntaxNode node)
    {
        // The word async stands in the declaration itself, for a lambda before its parameters.
        if (Function(node) is not { } function) yield break;
        var modifiers = function switch
        {
            MethodDeclarationSyntax method => method.Modifiers,
            LocalFunctionStatementSyntax local => local.Modifiers,
            AnonymousFunctionExpressionSyntax anonymous => anonymous.Modifiers,
            _ => default,
        };
        foreach (var modifier in modifiers)
        {
            if (modifier.IsKind(SyntaxKind.AsyncKeyword)) yield return modifier.Span;
        }
        foreach (var inside in Own(function))
        {
            var word = inside switch
            {
                AwaitExpressionSyntax wait => wait.AwaitKeyword,
                CommonForEachStatementSyntax each => each.AwaitKeyword,
                UsingStatementSyntax @using => @using.AwaitKeyword,
                LocalDeclarationStatementSyntax local => local.AwaitKeyword,
                _ => default,
            };
            yield return word.Span;
        }
    }

    private static IEnumerable<TextSpan> Branches(SyntaxNode node)
    {
        if (node.FirstAncestorOrSelf<IfStatementSyntax>() is not { } branch) yield break;
        while (branch.Parent is ElseClauseSyntax { Parent: IfStatementSyntax above }) branch = above;
        for (var next = branch; next is not null; next = next.Else?.Statement as IfStatementSyntax)
        {
            yield return next.IfKeyword.Span;
            if (next.Else is { } otherwise) yield return otherwise.ElseKeyword.Span;
        }
    }

    private static IEnumerable<TextSpan> Handlers(SyntaxNode node)
    {
        if (node.FirstAncestorOrSelf<TryStatementSyntax>() is not { } attempt) yield break;
        yield return attempt.TryKeyword.Span;
        foreach (var handler in attempt.Catches) yield return handler.CatchKeyword.Span;
        if (attempt.Finally is { } last) yield return last.FinallyKeyword.Span;
    }

    private static IEnumerable<TextSpan> Rounds(StatementSyntax loop)
    {
        switch (loop)
        {
            case ForStatementSyntax @for:
                yield return @for.ForKeyword.Span;
                break;
            case CommonForEachStatementSyntax each:
                yield return each.ForEachKeyword.Span;
                break;
            case WhileStatementSyntax @while:
                yield return @while.WhileKeyword.Span;
                break;
            case DoStatementSyntax @do:
                yield return @do.DoKeyword.Span;
                yield return @do.WhileKeyword.Span;
                break;
        }
        foreach (var span in Leaving(loop)) yield return span;
    }

    private static IEnumerable<TextSpan> Cases(SwitchStatementSyntax choice)
    {
        yield return choice.SwitchKeyword.Span;
        foreach (var label in choice.Sections.SelectMany(section => section.Labels)) yield return label.Keyword.Span;
        foreach (var span in Leaving(choice)) yield return span;
    }

    /// <summary>The words break and continue that are about a loop or a switch, and not about one inside of it.</summary>
    private static IEnumerable<TextSpan> Leaving(StatementSyntax around) =>
        from inside in Own(around)
        where inside is BreakStatementSyntax or ContinueStatementSyntax && Left(inside) == around
        select inside.GetFirstToken().Span;

    private static IEnumerable<TextSpan> Directives(DirectiveTriviaSyntax directive)
    {
        var related = directive.GetRelatedDirectives();
        return related.Count < 2 ? [] : related.Select(one => TextSpan.FromBounds(one.HashToken.SpanStart, one.DirectiveNameToken.Span.End));
    }

    /// <summary>What a break or continue is about.</summary>
    private static StatementSyntax? Left(SyntaxNode node)
    {
        bool goesOn = node.FirstAncestorOrSelf<StatementSyntax>() is ContinueStatementSyntax;
        for (var around = node.Parent; around is not null && !IsFunction(around); around = around.Parent)
        {
            if (IsLoop(around) || !goesOn && around is SwitchStatementSyntax) return (StatementSyntax)around;
        }
        return null;
    }

    private static StatementSyntax? Loop(SyntaxNode node) => node.AncestorsAndSelf().FirstOrDefault(IsLoop) as StatementSyntax;

    private static bool IsLoop(SyntaxNode node) => node is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax;

    private static SyntaxNode? Function(SyntaxNode node) => node.AncestorsAndSelf().FirstOrDefault(IsFunction);

    private static bool IsFunction(SyntaxNode node) =>
        node is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or CompilationUnitSyntax
        or PropertyDeclarationSyntax { ExpressionBody: not null } or IndexerDeclarationSyntax { ExpressionBody: not null };

    /// <summary>The nodes of a function without those of the functions inside of it.</summary>
    private static IEnumerable<SyntaxNode> Own(SyntaxNode function) => function.DescendantNodes(node => node == function || !IsFunction(node) && node is not BaseTypeDeclarationSyntax);
}
