using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>The parts of C# a save must leave alone; see <c>WpfStudio.Core.Text.ProtectedText</c>.</summary>
public sealed record CSharpProtectedSpans(IReadOnlyList<SourceRange> Verbatim, IReadOnlyList<SourceRange> LineBreaks);

/// <summary>
/// Reads C# for what a save must not alter, with the Roslyn parser in the calling process, so a plain save needs neither
/// the language worker nor a round trip to it, and works the same with it stopped.
/// </summary>
public static class CSharpProtectedText
{
    /// <summary>
    /// The literals, interpolated strings and disabled preprocessor text of C# (verbatim), and its block and documentation
    /// comments (line breaks kept, trailing spaces trimmed). Null when the text has syntax errors.
    /// </summary>
    public static CSharpProtectedSpans? Read(string text, CancellationToken token = default)
    {
        var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: token);
        var root = tree.GetRoot(token);
        if (root.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)) return null;
        var verbatim = new List<SourceRange>();
        var breaks = new List<SourceRange>();
        // An interpolated string is protected whole, holes included: a hole may hold its own literal.
        foreach (var item in root.DescendantNodesAndTokens(node => node is not InterpolatedStringExpressionSyntax))
        {
            if (item.IsNode)
            {
                if (item.AsNode() is InterpolatedStringExpressionSyntax interpolated) verbatim.Add(Span(interpolated.Span));
                continue;
            }
            var syntaxToken = item.AsToken();
            if (syntaxToken.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.Utf8StringLiteralToken or SyntaxKind.CharacterLiteralToken
                or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken
                or SyntaxKind.Utf8SingleLineRawStringLiteralToken or SyntaxKind.Utf8MultiLineRawStringLiteralToken)
                verbatim.Add(Span(syntaxToken.Span));
            foreach (var trivia in syntaxToken.LeadingTrivia.Concat(syntaxToken.TrailingTrivia))
            {
                switch (trivia.Kind())
                {
                    // Code the parser did not read can hold literals of its own.
                    case SyntaxKind.DisabledTextTrivia:
                        verbatim.Add(Span(trivia.Span));
                        break;
                    case SyntaxKind.MultiLineCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia or SyntaxKind.SingleLineDocumentationCommentTrivia:
                        breaks.Add(Span(trivia.Span));
                        break;
                }
            }
        }
        return new CSharpProtectedSpans(verbatim, breaks);
    }

    /// <summary>The reader <c>SaveTextProtection.Read</c> takes.</summary>
    public static (IReadOnlyList<SourceRange> Verbatim, IReadOnlyList<SourceRange> LineBreaks)? Ranges(string text, CancellationToken token) =>
        Read(text, token) is { } spans ? (spans.Verbatim, spans.LineBreaks) : null;

    private static SourceRange Span(Microsoft.CodeAnalysis.Text.TextSpan span) => new(span.Start, span.Length);
}
