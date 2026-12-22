using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>What a placeholder stands for in one search, with its constraints ready to test.</summary>
internal sealed record StructuralSearchSpec(string Name, StructuralSearchPlaceholderKind Kind, Regex? Text, string? TypeName, StructuralSearchLiteral Literal);

/// <summary>
/// What a placeholder bound to: one node, one identifier token, or a run of arguments, parameters or statements.
/// <paramref name="Span"/> is where it is in the searched file, without the trivia around it.
/// </summary>
internal sealed record StructuralSearchBound(SyntaxNode? Node, SyntaxToken Token, IReadOnlyList<SyntaxNode>? Run, TextSpan Span)
{
    public string Text(SourceText source) => Run is { Count: 0 } ? "" : Node is not null || Run is not null ? source.ToString(Span) : Token.Text;
}

/// <summary>A match before it is shown: where it is, the nodes it covers, what each placeholder bound to, and the type checks still to make.</summary>
internal sealed record StructuralSearchRawMatch(TextSpan Span, SyntaxNode First, IReadOnlyDictionary<string, StructuralSearchBound> Bindings,
    IReadOnlyList<(ExpressionSyntax Expression, string TypeName)> TypeChecks);

/// <summary>
/// Compares a pattern's syntax with a file's, node by node. Trivia and parentheses around an expression never matter; a statement
/// on its own and a block holding only that statement are the same where either may stand; a member's modifiers in the pattern
/// must all be there, in any order, and its attributes only matter when the pattern has some. Names are compared as written:
/// <c>this.</c> and aliases are not normalised.
/// </summary>
internal sealed class StructuralSearchMatcher
{
    private const int StepBudget = 200_000;
    private readonly StructuralSearchPattern _pattern;
    private readonly IReadOnlyDictionary<string, StructuralSearchSpec> _specs;
    private readonly Dictionary<string, StructuralSearchBound> _bound = new(StringComparer.Ordinal);
    private readonly List<string> _boundOrder = [];
    private readonly List<(ExpressionSyntax, string)> _checks = [];
    private int _steps;

    public StructuralSearchMatcher(StructuralSearchPattern pattern, IReadOnlyDictionary<string, StructuralSearchSpec> specs)
    {
        _pattern = pattern;
        _specs = specs;
    }

    /// <summary>Every match in the tree, in document order. Several statements match runs that do not overlap within a block.</summary>
    public IReadOnlyList<StructuralSearchRawMatch> Find(SyntaxNode root, CancellationToken token)
    {
        var matches = new List<StructuralSearchRawMatch>();
        if (_pattern.Shape == StructuralSearchShape.Statements && _pattern.Nodes.Count > 1 || _pattern.Shape == StructuralSearchShape.Statements && IsRun(_pattern.Nodes[0], out _))
        {
            foreach (var node in root.DescendantNodes())
            {
                var statements = node switch { BlockSyntax block => block.Statements, SwitchSectionSyntax section => section.Statements, _ => default(SyntaxList<StatementSyntax>?) };
                if (statements is not { } list) continue;
                token.ThrowIfCancellationRequested();
                var targets = list.Cast<SyntaxNode>().ToArray();
                for (int start = 0; start < targets.Length;)
                {
                    Reset();
                    if (Sequence(_pattern.Nodes, 0, targets, start, anchored: false, out int end) && end > start)
                    {
                        matches.Add(Capture(TextSpan.FromBounds(targets[start].SpanStart, targets[end - 1].Span.End), targets[start]));
                        start = end;
                    }
                    else start++;
                }
            }
            return [.. matches.OrderBy(match => match.Span.Start)];
        }
        var pattern = _pattern.Nodes[0];
        int kind = pattern.RawKind;
        int seen = 0;
        foreach (var node in root.DescendantNodes())
        {
            if (node.RawKind != kind) continue;
            if ((++seen & 255) == 0) token.ThrowIfCancellationRequested();
            Reset();
            if (Match(pattern, node)) matches.Add(Capture(node.Span, node));
        }
        return matches;
    }

    private void Reset()
    {
        _bound.Clear();
        _boundOrder.Clear();
        _checks.Clear();
        _steps = 0;
    }

    private StructuralSearchRawMatch Capture(TextSpan span, SyntaxNode first) =>
        new(span, first, new Dictionary<string, StructuralSearchBound>(_bound, StringComparer.Ordinal), [.. _checks]);

    private (int Bindings, int Checks) Mark() => (_boundOrder.Count, _checks.Count);

    private void Undo((int Bindings, int Checks) mark)
    {
        while (_boundOrder.Count > mark.Bindings)
        {
            _bound.Remove(_boundOrder[^1]);
            _boundOrder.RemoveAt(_boundOrder.Count - 1);
        }
        if (_checks.Count > mark.Checks) _checks.RemoveRange(mark.Checks, _checks.Count - mark.Checks);
    }

    private void Bind(string name, StructuralSearchBound bound)
    {
        _bound[name] = bound;
        _boundOrder.Add(name);
    }

    // ------------------------------------------------------------------ nodes

    private bool Match(SyntaxNode pattern, SyntaxNode target)
    {
        if (++_steps > StepBudget) return false;
        if (pattern is ExpressionSyntax patternExpression) pattern = StructuralSearchPattern.Unparenthesize(patternExpression);
        if (target is ExpressionSyntax targetExpression) target = StructuralSearchPattern.Unparenthesize(targetExpression);
        if (pattern is IdentifierNameSyntax name && StructuralSearchPattern.IsPlaceholder(name.Identifier.ValueText)
            && _specs.TryGetValue(StructuralSearchPattern.NameOf(name.Identifier.ValueText), out var spec)
            && spec.Kind is not StructuralSearchPlaceholderKind.Statements)
            return BindNode(spec, target);
        // Statements standing alone as the body of an if or a loop: the one statement there, or the block.
        if (pattern is ExpressionStatementSyntax && target is StatementSyntax && IsRun(pattern, out var statements))
        {
            if (_bound.TryGetValue(statements.Name, out var earlier))
                return earlier.Run is [var single] && SyntaxFactory.AreEquivalent(single, target, topLevel: false);
            if (statements.Text is { } text && !Test(text, target.ToString())) return false;
            Bind(statements.Name, new(null, default, [target], target.Span));
            return true;
        }
        if (pattern is StatementSyntax && target is StatementSyntax)
        {
            if (pattern is not BlockSyntax && target is BlockSyntax { Statements: [var only] } && IsEmbedded(target)) target = only;
            else if (pattern is BlockSyntax { Statements: [var lone] } && target is not BlockSyntax && IsEmbedded(pattern) && !IsRun(lone, out _)) pattern = lone;
        }
        if (pattern.RawKind != target.RawKind) return false;
        switch (pattern)
        {
            case BaseArgumentListSyntax arguments:
                return Sequence([.. arguments.Arguments], 0, [.. ((BaseArgumentListSyntax)target).Arguments], 0, anchored: true, out _);
            case BaseParameterListSyntax parameters:
                return Sequence([.. parameters.Parameters], 0, [.. ((BaseParameterListSyntax)target).Parameters], 0, anchored: true, out _);
            case BlockSyntax block:
                return Sequence([.. block.Statements], 0, [.. ((BlockSyntax)target).Statements], 0, anchored: true, out _);
        }
        var patternModifiers = Modifiers(pattern);
        var targetModifiers = Modifiers(target);
        foreach (var modifier in patternModifiers)
            if (!targetModifiers.Any(other => other.RawKind == modifier.RawKind)) return false;
        bool skipAttributes = !pattern.ChildNodes().OfType<AttributeListSyntax>().Any();
        var patternChildren = Children(pattern, patternModifiers, skipAttributes);
        var targetChildren = Children(target, targetModifiers, skipAttributes);
        if (patternChildren.Count != targetChildren.Count) return false;
        for (int index = 0; index < patternChildren.Count; index++)
        {
            var (left, right) = (patternChildren[index], targetChildren[index]);
            if (left.IsNode != right.IsNode) return false;
            if (left.IsNode ? !Match(left.AsNode()!, right.AsNode()!) : !MatchToken(left.AsToken(), right.AsToken())) return false;
        }
        return true;
    }

    private bool MatchToken(SyntaxToken pattern, SyntaxToken target)
    {
        if (pattern.IsKind(SyntaxKind.IdentifierToken) && StructuralSearchPattern.IsPlaceholder(pattern.ValueText)
            && _specs.TryGetValue(StructuralSearchPattern.NameOf(pattern.ValueText), out var spec))
        {
            if (!target.IsKind(SyntaxKind.IdentifierToken)) return false;
            if (_bound.TryGetValue(spec.Name, out var earlier)) return BoundText(earlier) == target.ValueText;
            if (spec.Text is { } regex && !Test(regex, target.ValueText)) return false;
            Bind(spec.Name, new(null, target, null, target.Span));
            return true;
        }
        if (pattern.RawKind != target.RawKind) return false;
        // 1 and 1L are both numeric literals with the value 1: their text tells them apart. Elsewhere "a" and @"a" are the same.
        return pattern.IsKind(SyntaxKind.NumericLiteralToken) ? pattern.Text == target.Text : pattern.ValueText == target.ValueText;
    }

    private static string BoundText(StructuralSearchBound bound) => bound.Node is IdentifierNameSyntax identifier ? identifier.Identifier.ValueText
        : bound.Node?.ToString() ?? bound.Token.ValueText;

    private bool BindNode(StructuralSearchSpec spec, SyntaxNode target)
    {
        bool fits = spec.Kind switch
        {
            StructuralSearchPlaceholderKind.Identifier => target is IdentifierNameSyntax,
            StructuralSearchPlaceholderKind.Type => target is TypeSyntax,
            _ => target is ExpressionSyntax
        };
        if (!fits) return false;
        if (_bound.TryGetValue(spec.Name, out var earlier)) return Equivalent(earlier, target);
        if (spec.Literal != StructuralSearchLiteral.Any && IsLiteral(target) != (spec.Literal == StructuralSearchLiteral.LiteralOnly)) return false;
        if (spec.Text is { } regex && !Test(regex, target.ToString())) return false;
        if (spec.TypeName is { Length: > 0 } typeName && target is ExpressionSyntax expression) _checks.Add((expression, typeName));
        Bind(spec.Name, new(target, default, null, target.Span));
        return true;
    }

    private static bool Equivalent(StructuralSearchBound earlier, SyntaxNode target)
    {
        if (earlier.Node is null) return earlier.Run is null && target is IdentifierNameSyntax name && name.Identifier.ValueText == earlier.Token.ValueText;
        var left = earlier.Node is ExpressionSyntax expression ? StructuralSearchPattern.Unparenthesize(expression) : earlier.Node;
        return SyntaxFactory.AreEquivalent(left, target, topLevel: false);
    }

    internal static bool IsLiteral(SyntaxNode node) => node switch
    {
        LiteralExpressionSyntax => true,
        PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression } } unary
            => unary.IsKind(SyntaxKind.UnaryMinusExpression) || unary.IsKind(SyntaxKind.UnaryPlusExpression),
        _ => false
    };

    private static bool Test(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>A statement that stands as the body of an if, else, loop, using, lock or fixed, where a block of one statement means the same.</summary>
    internal static bool IsEmbedded(SyntaxNode statement) => statement.Parent is IfStatementSyntax or ElseClauseSyntax or WhileStatementSyntax or DoStatementSyntax
        or ForStatementSyntax or CommonForEachStatementSyntax or UsingStatementSyntax or LockStatementSyntax or FixedStatementSyntax;

    private static SyntaxTokenList Modifiers(SyntaxNode node) => node switch
    {
        MemberDeclarationSyntax member => member.Modifiers,
        LocalFunctionStatementSyntax function => function.Modifiers,
        LocalDeclarationStatementSyntax local => local.Modifiers,
        ParameterSyntax parameter => parameter.Modifiers,
        AccessorDeclarationSyntax accessor => accessor.Modifiers,
        AnonymousFunctionExpressionSyntax function => function.Modifiers,
        _ => default
    };

    private static List<SyntaxNodeOrToken> Children(SyntaxNode node, SyntaxTokenList modifiers, bool skipAttributes)
    {
        var children = new List<SyntaxNodeOrToken>();
        foreach (var child in node.ChildNodesAndTokens())
        {
            if (child.IsNode && skipAttributes && child.AsNode() is AttributeListSyntax) continue;
            if (child.IsToken && modifiers.Count != 0 && modifiers.Contains(child.AsToken())) continue;
            children.Add(child);
        }
        return children;
    }

    // ------------------------------------------------------------------ runs

    /// <summary>A placeholder that stands for a run: arguments, parameters or statements.</summary>
    private bool IsRun(SyntaxNode node, out StructuralSearchSpec spec)
    {
        spec = null!;
        string? identifier = node switch
        {
            ArgumentSyntax { NameColon: null, Expression: IdentifierNameSyntax name } argument when argument.RefKindKeyword.IsKind(SyntaxKind.None) => name.Identifier.ValueText,
            ParameterSyntax { Type: IdentifierNameSyntax type } parameter when parameter.Identifier.ValueText == type.Identifier.ValueText => type.Identifier.ValueText,
            ExpressionStatementSyntax { Expression: IdentifierNameSyntax name } => name.Identifier.ValueText,
            _ => null
        };
        if (identifier is null || !StructuralSearchPattern.IsPlaceholder(identifier)) return false;
        if (!_specs.TryGetValue(StructuralSearchPattern.NameOf(identifier), out var found)) return false;
        bool run = node is ExpressionStatementSyntax ? found.Kind == StructuralSearchPlaceholderKind.Statements : found.Kind == StructuralSearchPlaceholderKind.Arguments;
        spec = found;
        return run;
    }

    /// <summary>
    /// Matches <paramref name="patterns"/> from <paramref name="patternIndex"/> against <paramref name="targets"/> from
    /// <paramref name="targetIndex"/>. A run takes as many items as it can and gives them back one at a time until the rest
    /// matches. Unanchored, the targets may go on after the pattern ends; <paramref name="end"/> is where the match stopped.
    /// </summary>
    private bool Sequence(IReadOnlyList<SyntaxNode> patterns, int patternIndex, IReadOnlyList<SyntaxNode> targets, int targetIndex, bool anchored, out int end)
    {
        end = targetIndex;
        if (++_steps > StepBudget) return false;
        if (patternIndex == patterns.Count) return !anchored || targetIndex == targets.Count;
        var mark = Mark();
        if (IsRun(patterns[patternIndex], out var spec))
        {
            if (_bound.TryGetValue(spec.Name, out var earlier))
            {
                var run = earlier.Run ?? [];
                if (targetIndex + run.Count > targets.Count) return false;
                for (int index = 0; index < run.Count; index++)
                    if (!SyntaxFactory.AreEquivalent(run[index], targets[targetIndex + index], topLevel: false)) return false;
                return Sequence(patterns, patternIndex + 1, targets, targetIndex + run.Count, anchored, out end);
            }
            for (int length = targets.Count - targetIndex; length >= 0; length--)
            {
                var taken = targets.Skip(targetIndex).Take(length).ToArray();
                var span = length == 0 ? default : TextSpan.FromBounds(taken[0].SpanStart, taken[^1].Span.End);
                if (spec.Text is { } regex && !Test(regex, length == 0 ? "" : taken[0].SyntaxTree.GetText().ToString(span))) continue;
                Bind(spec.Name, new(null, default, taken, span));
                if (Sequence(patterns, patternIndex + 1, targets, targetIndex + length, anchored, out end)) return true;
                Undo(mark);
            }
            return false;
        }
        if (targetIndex >= targets.Count) return false;
        if (Match(patterns[patternIndex], targets[targetIndex]) && Sequence(patterns, patternIndex + 1, targets, targetIndex + 1, anchored, out end)) return true;
        Undo(mark);
        return false;
    }
}
