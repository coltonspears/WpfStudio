using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Writes a structural replace into one file. The replacement's placeholders are filled with the text each bound to, an
/// expression in brackets where C# precedence needs them, the result is read again as the pattern's kind of code, and each
/// match's span (never its leading or trailing trivia, so comments around it stay) is replaced. Where matches overlap the
/// outermost is replaced and those inside it are left out. The replaced spans are then formatted with the file's rules.
/// </summary>
internal static partial class StructuralSearchRewriter
{
    [GeneratedRegex("\r\n|\r|\n", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreak();

    /// <summary>The rewritten document and what happened to the matches.</summary>
    public sealed record Outcome(Document Document, int Replaced, int Nested, int Failed);

    public static async Task<Outcome> RewriteAsync(Document document, IReadOnlyList<StructuralSearchRawMatch> matches, StructuralSearchPattern pattern,
        string replacement, CancellationToken token)
    {
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        // The file's own line ending, whatever the machine's: what the replacement adds and the formatter lays out uses it.
        var newLine = NewLineOf(text);
        var kept = new List<StructuralSearchRawMatch>();
        int nested = 0, failed = 0, end = -1;
        foreach (var match in matches.OrderBy(match => match.Span.Start).ThenByDescending(match => match.Span.Length))
        {
            if (match.Span.Start < end)
            {
                nested++;
                continue;
            }
            kept.Add(match);
            end = match.Span.End;
        }
        var changes = new List<TextChange>();
        foreach (var match in kept)
        {
            token.ThrowIfCancellationRequested();
            if (Fill(pattern, replacement, match, text, newLine) is { } filled) changes.Add(new(match.Span, filled));
            else failed++;
        }
        if (changes.Count == 0) return new(document, 0, nested, failed);
        var changed = document.WithText(text.WithChanges(changes));
        // Where each replacement now stands, for the formatter.
        var spans = new List<TextSpan>();
        int shift = 0;
        foreach (var change in changes)
        {
            // From the end of the code before it on the line, so a block put after if (c) can go on lines of its own.
            int space = 0;
            while (change.Span.Start - space > 0 && text[change.Span.Start - space - 1] is ' ' or '\t') space++;
            spans.Add(new(change.Span.Start + shift - space, change.NewText!.Length + space));
            shift += change.NewText!.Length - change.Span.Length;
        }
        var options = (await changed.GetOptionsAsync(token).ConfigureAwait(false)).WithChangedOption(FormattingOptions.NewLine, LanguageNames.CSharp, newLine);
        var formatted = await Formatter.FormatAsync(changed, spans, options, token).ConfigureAwait(false);
        return new(formatted, changes.Count, nested, failed);
    }

    /// <summary>The replacement for one match as text, or null when it does not read as the pattern's kind of code.</summary>
    internal static string? Fill(StructuralSearchPattern pattern, string replacement, StructuralSearchRawMatch match, SourceText source, string newLine)
    {
        // The line breaks the replacement is written with become the file's; the bound code keeps its own, exactly.
        replacement = LineBreak().Replace(replacement, newLine);
        var builder = new StringBuilder();
        var brackets = new List<int>();
        int copied = 0;
        foreach (Match placeholder in StructuralSearchPattern.PlaceholderSyntax().Matches(replacement))
        {
            builder.Append(replacement, copied, placeholder.Index - copied);
            copied = placeholder.Index + placeholder.Length;
            if (!match.Bindings.TryGetValue(placeholder.Groups[1].Value, out var bound)) return null;
            var value = bound.Text(source);
            // One argument bound by an arguments placeholder is put in brackets like an expression would be.
            var single = bound.Node ?? (bound.Run is [ArgumentSyntax { NameColon: null, Expression: var argument } only] && only.RefKindKeyword.IsKind(SyntaxKind.None) ? argument : null);
            if (single is ExpressionSyntax expression && !IsPrimary(expression))
            {
                brackets.Add(builder.Length);
                value = "(" + value + ")";
            }
            if (bound.Run is { Count: 0 })
            {
                // An empty run takes one separating comma with it: Log($first$, $rest$) with no rest is Log(a).
                int before = builder.Length - 1;
                while (before >= 0 && char.IsWhiteSpace(builder[before])) before--;
                if (before >= 0 && builder[before] == ',') builder.Length = before;
                else
                {
                    int after = copied;
                    while (after < replacement.Length && char.IsWhiteSpace(replacement[after])) after++;
                    if (after < replacement.Length && replacement[after] == ',')
                    {
                        copied = after + 1;
                        while (copied < replacement.Length && replacement[copied] is ' ' or '\t') copied++;
                    }
                }
            }
            // Statements bring their own semicolons.
            bool statements = pattern.Possible.TryGetValue(placeholder.Groups[1].Value, out var kinds) && kinds is [StructuralSearchPlaceholderKind.Statements];
            if (statements && copied < replacement.Length && replacement[copied] == ';') copied++;
            builder.Append(value);
        }
        builder.Append(replacement, copied, replacement.Length - copied);
        var filled = builder.ToString();
        // Read as it is: the code put in can hold $name$ itself, in a string or a comment, which is not a placeholder.
        var parsed = StructuralSearchPattern.ParsedText.ParseFilled(filled, pattern.Shape);
        if (parsed.Errors.Count != 0) return null;
        var root = parsed.Root;
        // The brackets added around placeholders where C# does not need them come out again.
        var added = root.DescendantNodesAndSelf().OfType<ParenthesizedExpressionSyntax>()
            .Where(node => brackets.Contains(parsed.ToOriginal(node.SpanStart)) && !NeedsParentheses(node.Expression, node) && !RunsTogetherWithout(node)).ToArray();
        if (added.Length != 0)
            root = root.ReplaceNodes(added, (original, rewritten) => ((ParenthesizedExpressionSyntax)rewritten).Expression.WithTriviaFrom(rewritten));
        string result;
        switch (pattern.Shape)
        {
            case StructuralSearchShape.Statements:
                var statements = ((BlockSyntax)root).Statements;
                result = statements.Count == 0 ? "" : root.ToFullString()[(statements[0].SpanStart - root.FullSpan.Start)..(statements[^1].Span.End - root.FullSpan.Start)];
                // The body of an if, else or loop without braces takes one statement: several, or a declaration, get a block
                // so they all stay under it (if (c) Save(); rewritten as Save(); Audit(); must not run Audit() always).
                if (StructuralSearchMatcher.IsEmbedded(match.First) && statements is not [not (LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax or LabeledStatementSyntax)])
                    result = "{" + newLine + result + newLine + "}";
                break;
            case StructuralSearchShape.Expression:
                result = root.ToString();
                // The match's place may need brackets the pattern's did not: !x.Equals(y) rewritten as x == y.
                // So may its neighbours in the file: a-Negate(b) rewritten as a--b would read as a decrement.
                if (match.First is ExpressionSyntax place && root is ExpressionSyntax rewritten
                    && (NeedsParentheses(rewritten, place) || RunTogether(place.GetFirstToken().GetPreviousToken(), rewritten.GetFirstToken().WithoutTrivia())
                        || RunTogether(rewritten.GetLastToken().WithoutTrivia(), place.GetLastToken().GetNextToken())))
                    result = "(" + result + ")";
                break;
            default:
                result = root.ToString();
                break;
        }
        return result;
    }

    /// <summary>The first line break of the file, or the machine's for a file of one line.</summary>
    internal static string NewLineOf(SourceText text)
    {
        foreach (var line in text.Lines)
            if (line.EndIncludingLineBreak > line.End) return text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
        return Environment.NewLine;
    }

    // ------------------------------------------------------------------ token boundaries

    /// <summary>
    /// True when taking away <paramref name="brackets"/> would put two tokens side by side that C# reads as one: -(-a) is not
    /// --a, a-(-b) is not a--b, &amp;(&amp;x) is not &amp;&amp;x.
    /// </summary>
    private static bool RunsTogetherWithout(ParenthesizedExpressionSyntax brackets) =>
        !brackets.GetLeadingTrivia().Any() && RunTogether(brackets.GetFirstToken().GetPreviousToken(), brackets.Expression.GetFirstToken())
        || !brackets.GetTrailingTrivia().Any() && RunTogether(brackets.Expression.GetLastToken(), brackets.GetLastToken().GetNextToken());

    /// <summary>True when <paramref name="left"/> written right before <paramref name="right"/>, with nothing between, reads as other tokens.</summary>
    private static bool RunTogether(SyntaxToken left, SyntaxToken right)
    {
        if (left.IsKind(SyntaxKind.None) || right.IsKind(SyntaxKind.None) || left.HasTrailingTrivia || right.HasLeadingTrivia) return false;
        return SyntaxFactory.ParseTokens(left.Text + right.Text).First().Text != left.Text;
    }

    // ------------------------------------------------------------------ precedence

    private enum Precedence { Assignment, Conditional, Coalesce, LogicalOr, LogicalAnd, BitwiseOr, BitwiseXor, BitwiseAnd, Equality, Relational, Shift, Additive, Multiplicative, With, Switch, Range, Unary, Primary }

    internal static bool IsPrimary(ExpressionSyntax expression) => Of(expression) == Precedence.Primary;

    private static Precedence Of(ExpressionSyntax expression) => expression.Kind() switch
    {
        SyntaxKind.SimpleAssignmentExpression or SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression or SyntaxKind.MultiplyAssignmentExpression
            or SyntaxKind.DivideAssignmentExpression or SyntaxKind.ModuloAssignmentExpression or SyntaxKind.AndAssignmentExpression or SyntaxKind.ExclusiveOrAssignmentExpression
            or SyntaxKind.OrAssignmentExpression or SyntaxKind.LeftShiftAssignmentExpression or SyntaxKind.RightShiftAssignmentExpression
            or SyntaxKind.UnsignedRightShiftAssignmentExpression or SyntaxKind.CoalesceAssignmentExpression
            or SyntaxKind.SimpleLambdaExpression or SyntaxKind.ParenthesizedLambdaExpression or SyntaxKind.AnonymousMethodExpression
            or SyntaxKind.ThrowExpression or SyntaxKind.QueryExpression => Precedence.Assignment,
        SyntaxKind.ConditionalExpression => Precedence.Conditional,
        SyntaxKind.CoalesceExpression => Precedence.Coalesce,
        SyntaxKind.LogicalOrExpression => Precedence.LogicalOr,
        SyntaxKind.LogicalAndExpression => Precedence.LogicalAnd,
        SyntaxKind.BitwiseOrExpression => Precedence.BitwiseOr,
        SyntaxKind.ExclusiveOrExpression => Precedence.BitwiseXor,
        SyntaxKind.BitwiseAndExpression => Precedence.BitwiseAnd,
        SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression => Precedence.Equality,
        SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression
            or SyntaxKind.IsExpression or SyntaxKind.AsExpression or SyntaxKind.IsPatternExpression => Precedence.Relational,
        SyntaxKind.LeftShiftExpression or SyntaxKind.RightShiftExpression or SyntaxKind.UnsignedRightShiftExpression => Precedence.Shift,
        SyntaxKind.AddExpression or SyntaxKind.SubtractExpression => Precedence.Additive,
        SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression => Precedence.Multiplicative,
        SyntaxKind.WithExpression => Precedence.With,
        SyntaxKind.SwitchExpression => Precedence.Switch,
        SyntaxKind.RangeExpression => Precedence.Range,
        SyntaxKind.UnaryPlusExpression or SyntaxKind.UnaryMinusExpression or SyntaxKind.LogicalNotExpression or SyntaxKind.BitwiseNotExpression
            or SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression or SyntaxKind.CastExpression or SyntaxKind.AwaitExpression
            or SyntaxKind.AddressOfExpression or SyntaxKind.PointerIndirectionExpression or SyntaxKind.IndexExpression or SyntaxKind.RefExpression => Precedence.Unary,
        _ => Precedence.Primary
    };

    /// <summary>
    /// True when <paramref name="inner"/>, put where <paramref name="occupant"/> stands, needs brackets to keep its meaning:
    /// its operator binds more loosely than the one around it, or as tightly on the side that would regroup it.
    /// </summary>
    internal static bool NeedsParentheses(ExpressionSyntax inner, ExpressionSyntax occupant)
    {
        var parent = occupant.Parent;
        var precedence = Of(inner);
        switch (parent)
        {
            // A conditional in an interpolation would read its colon as a format.
            case InterpolationSyntax:
                return inner.IsKind(SyntaxKind.ConditionalExpression);
            case ParenthesizedExpressionSyntax:
                return false;
            case MemberAccessExpressionSyntax access when access.Expression == occupant:
                return precedence < Precedence.Primary;
            case ConditionalAccessExpressionSyntax conditional when conditional.Expression == occupant:
                return precedence < Precedence.Primary;
            case ElementAccessExpressionSyntax element when element.Expression == occupant:
                return precedence < Precedence.Primary;
            case InvocationExpressionSyntax invocation when invocation.Expression == occupant:
                return precedence < Precedence.Primary;
            case PostfixUnaryExpressionSyntax:
                return precedence < Precedence.Primary;
            case CastExpressionSyntax cast when cast.Expression == occupant:
                return precedence < Precedence.Unary || inner is PrefixUnaryExpressionSyntax && !inner.IsKind(SyntaxKind.LogicalNotExpression) && !inner.IsKind(SyntaxKind.BitwiseNotExpression);
            case PrefixUnaryExpressionSyntax or AwaitExpressionSyntax:
                return precedence < Precedence.Unary;
            case SwitchExpressionSyntax @switch when @switch.GoverningExpression == occupant:
                return precedence < Precedence.Unary;
            case WithExpressionSyntax with when with.Expression == occupant:
                return precedence < Precedence.Switch;
            case RangeExpressionSyntax:
                return precedence < Precedence.Unary;
            case IsPatternExpressionSyntax pattern when pattern.Expression == occupant:
                return precedence < Precedence.Relational;
            case ConditionalExpressionSyntax conditional:
                return conditional.Condition == occupant ? precedence <= Precedence.Conditional : precedence < Precedence.Conditional && !inner.IsKind(SyntaxKind.ThrowExpression)
                    && Of(inner) != Precedence.Assignment;
            case AssignmentExpressionSyntax assignment:
                return assignment.Left == occupant && precedence < Precedence.Unary;
            case BinaryExpressionSyntax binary:
                var outer = Of(binary);
                if (binary.Right == occupant && (binary.IsKind(SyntaxKind.IsExpression) || binary.IsKind(SyntaxKind.AsExpression))) return false;
                if (precedence != outer) return precedence < outer;
                // The same operator level groups from the left, except ?? which groups from the right.
                return binary.IsKind(SyntaxKind.CoalesceExpression) ? binary.Left == occupant : binary.Right == occupant;
            case ExpressionSyntax:
                return precedence < Precedence.Unary;
            default:
                return false;
        }
    }
}
