using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace;

/// <summary>
/// Formats what a typed ';' or '}' has completed: the statement, member or block that ends there, and nothing after it. A type is
/// not laid out again as a whole when its last brace is typed; only that brace is put in its place.
/// </summary>
internal static class TypedFormatting
{
    /// <param name="document">The document with the character already in it.</param>
    /// <param name="position">Right behind the typed character.</param>
    /// <param name="token">Ends the work when the answer is no longer wanted.</param>
    public static async Task<IReadOnlyList<TextChange>> ChangesAsync(Document document, int position, CancellationToken token)
    {
        if (await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root) return [];
        if (Completed(root, position) is not { } span) return [];
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        // The formatter indents a line only when it is given what comes before it as well.
        int line = text.Lines.GetLineFromPosition(span.Start).Start;
        bool isFirstOnLine = string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(line, span.Start)));
        int start = isFirstOnLine ? line : span.Start;
        var given = isFirstOnLine ? TextSpan.FromBounds(root.FindToken(span.Start).GetPreviousToken().Span.End, position) : span;
        var formatted = await Formatter.FormatAsync(document, given, cancellationToken: token).ConfigureAwait(false);
        var changes = await formatted.GetTextChangesAsync(document, token).ConfigureAwait(false);
        return
        [
            .. KeepLineEndings(text, changes)
                .Select(change => Trim(text, change))
                .Where(change => change.Span.Start >= start && change.Span.End <= position)
                // The space the formatter wants between the typed character and what follows it is not the caret's to jump over.
                .Select(change => change.Span.End == position ? new TextChange(change.Span, change.NewText!.TrimEnd()) : change)
                .Where(change => change.Span.Length > 0 || change.NewText!.Length > 0)
        ];
    }

    /// <summary>The change without what it leaves as it is at either end, such as the line break before a line it indents.</summary>
    private static TextChange Trim(SourceText text, TextChange change)
    {
        var before = text.ToString(change.Span);
        var after = change.NewText ?? "";
        int most = Math.Min(before.Length, after.Length);
        int same = before.AsSpan().CommonPrefixLength(after);
        int sameEnd = 0;
        while (sameEnd < most - same && before[^(sameEnd + 1)] == after[^(sameEnd + 1)]) sameEnd++;
        return new(TextSpan.FromBounds(change.Span.Start + same, change.Span.End - sameEnd), after[same..^sameEnd]);
    }

    /// <summary>The formatter breaks lines as Windows does, also in a file that does not.</summary>
    public static IEnumerable<TextChange> KeepLineEndings(SourceText text, IEnumerable<TextChange> changes)
    {
        var first = text.Lines[0];
        var newLine = text.ToString(TextSpan.FromBounds(first.End, first.EndIncludingLineBreak));
        return newLine.Length == 0 ? changes : changes.Select(change => new TextChange(change.Span, change.NewText?.ReplaceLineEndings(newLine) ?? ""));
    }

    /// <summary>What the character before <paramref name="position"/> has completed; null when that is nothing, or code with an error in it.</summary>
    internal static TextSpan? Completed(SyntaxNode root, int position)
    {
        if (position <= 0 || position > root.FullSpan.End) return null;
        var typed = root.FindToken(position - 1);
        if (typed.IsMissing || typed.Span.End != position || typed.Parent is not { } parent) return null;
        var whole = typed.Kind() switch
        {
            // The outermost that ends here: the 'if' with its only statement, and not the statement alone.
            SyntaxKind.SemicolonToken => parent.AncestorsAndSelf()
                .TakeWhile(node => node.Span.End == position)
                .LastOrDefault(node => node is StatementSyntax or AccessorDeclarationSyntax or UsingDirectiveSyntax || node is MemberDeclarationSyntax and not BaseNamespaceDeclarationSyntax),
            SyntaxKind.CloseBraceToken => parent switch
            {
                InterpolationSyntax => null,
                BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax => null,
                BlockSyntax { Parent: not (BlockSyntax or GlobalStatementSyntax or SwitchSectionSyntax) and { } owner } => owner,
                AccessorListSyntax { Parent: { } member } => member,
                _ => parent,
            },
            _ => null,
        };
        if (whole is null) return typed.Kind() is SyntaxKind.CloseBraceToken && parent is not InterpolationSyntax ? typed.Span : null;
        if (whole.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)) return null;
        return TextSpan.FromBounds(whole.SpanStart, position);
    }
}
