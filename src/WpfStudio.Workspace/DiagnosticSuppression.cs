using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace;

/// <summary>
/// The edits that suppress one C# diagnostic: <c>#pragma warning disable</c> and <c>restore</c> lines around the lines it covers, or an
/// <c>[assembly: SuppressMessage]</c> attribute in the project's <c>GlobalSuppressions.cs</c>, created when there is none. Only the
/// edits are produced; applying them is the caller's.
/// </summary>
public static class DiagnosticSuppression
{
    public const string FileName = "GlobalSuppressions.cs";

    // Visual Studio's opening comment for the file, so a file either one writes reads the same.
    private static readonly string[] HeaderLines =
    [
        "// This file is used by Code Analysis to maintain SuppressMessage", "// attributes that are applied to this project.",
        "// Project-level suppressions either have no target or are given", "// a specific target and scoped to a namespace, type, member, etc.",
        "", "using System.Diagnostics.CodeAnalysis;", "", "",
    ];

    /// <summary>
    /// Where the problem is now: its reported span when that still fits the text and starts on the reported line, otherwise the reported
    /// line and column (a problem from a build has no span), as an empty span. The reported line is the one <c>#line</c> maps to, while the
    /// span is where the text really is, so with <paramref name="tree"/> both are compared through its mapping; a mapped line that more than
    /// one line of the file is reported as is refused rather than guessed, since a guess would put the pragma around other code.
    /// </summary>
    public static TextSpan Locate(SourceText text, int start, int length, int line, int column, SyntaxTree? tree = null)
    {
        if ((start > 0 || length > 0) && start >= 0 && length >= 0 && start + length <= text.Length
            && (line <= 0 || ReportedLine(text, tree, start) == line))
            return new TextSpan(start, length);
        if (line < 1) throw new InvalidOperationException("The problem's line is no longer in the file. Check the file again and retry.");
        TextLine? shown = null;
        foreach (var candidate in text.Lines)
        {
            if (ReportedLine(text, tree, candidate.Start) != line) continue;
            if (shown is not null) throw new InvalidOperationException($"#line directives in this file make more than one line read as line {line}, so the problem cannot be placed. Suppress it by hand or set the rule's severity.");
            shown = candidate;
        }
        if (shown is not { } found) throw new InvalidOperationException("The problem's line is no longer in the file. Check the file again and retry.");
        return new TextSpan(found.Start + Math.Clamp(column - 1, 0, found.Span.Length), 0);
    }

    // The line a problem at `position` is reported on: the one #line maps it to in this file, or 0 for a line mapped to another file.
    private static int ReportedLine(SourceText text, SyntaxTree? tree, int position)
    {
        if (tree is null) return text.Lines.GetLineFromPosition(position).LineNumber + 1;
        var mapped = tree.GetMappedLineSpan(new TextSpan(position, 0));
        return mapped.HasMappedPath && !string.Equals(mapped.Path, tree.FilePath, StringComparison.OrdinalIgnoreCase) ? 0 : mapped.StartLinePosition.Line + 1;
    }

    /// <summary>
    /// <c>#pragma warning disable</c> before the first line of <paramref name="span"/> and <c>restore</c> after its last, both at the first
    /// line's indentation. A line inside a documentation comment, a multi-line comment or a multi-line string grows to the whole of it,
    /// since a directive in the middle would cut it in two.
    /// </summary>
    public static async Task<CodeActionFileChange> InSourceAsync(Document document, string id, TextSpan span, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("This file has no C# syntax tree.");
        var lines = text.Lines;
        int first = lines.GetLineFromPosition(span.Start).LineNumber, last = lines.GetLineFromPosition(span.End).LineNumber;
        // A span that ends with a line break ends on the line before.
        if (span.Length > 0 && last > first && span.End == lines[last].Start) last--;
        for (var moved = true; moved;)
        {
            moved = false;
            if (Straddling(root, lines[first].Start) is { } above && lines.GetLineFromPosition(above.Start).LineNumber < first)
            {
                first = lines.GetLineFromPosition(above.Start).LineNumber;
                moved = true;
            }
            if (last + 1 < lines.Count && Straddling(root, lines[last + 1].Start) is { } below && lines.GetLineFromPosition(below.End - 1).LineNumber > last)
            {
                last = lines.GetLineFromPosition(below.End - 1).LineNumber;
                moved = true;
            }
        }
        var newLine = NewLineOf(text);
        var firstLine = lines[first];
        var indent = text.ToString(TextSpan.FromBounds(firstLine.Start, firstLine.Start + LeadingWhitespace(text, firstLine)));
        var lastLine = lines[last];
        TextChange[] changes = lastLine.EndIncludingLineBreak > lastLine.End
            ? [new(new TextSpan(firstLine.Start, 0), indent + "#pragma warning disable " + id + newLine), new(new TextSpan(lastLine.EndIncludingLineBreak, 0), indent + "#pragma warning restore " + id + newLine)]
            : [new(new TextSpan(firstLine.Start, 0), indent + "#pragma warning disable " + id + newLine), new(new TextSpan(lastLine.End, 0), newLine + indent + "#pragma warning restore " + id)];
        return new(document.FilePath ?? document.Name, text, text.WithChanges(changes), changes);
    }

    /// <summary>
    /// An <c>[assembly: SuppressMessage]</c> for the diagnostic in the type, member or namespace that holds <paramref name="span"/>, appended to
    /// the project's <c>GlobalSuppressions.cs</c>. <paramref name="existing"/> is that file's current text when it exists, and null when it is to
    /// be created at <paramref name="path"/>. The attribute does not reach compiler warnings, so callers offer this only for analyzer rules.
    /// </summary>
    public static async Task<CodeActionFileChange> InSuppressionFileAsync(Document document, string id, string category, string title, TextSpan span,
        string path, SourceText? existing, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("This file has no C# semantic model.");
        var root = await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        var symbol = TargetOf(model, root.FindNode(span, getInnermostNodeForTie: true), cancellationToken)
            ?? throw new InvalidOperationException("This problem is not inside a type, member or namespace, so a suppression file cannot name it. Suppress it in source instead.");
        var target = "~" + symbol.GetDocumentationCommentId();
        var scope = symbol switch { INamespaceSymbol => "namespace", INamedTypeSymbol => "type", _ => "member" };
        var text = existing?.ToString() ?? "";
        var newLine = existing is null ? NewLineOf(await document.GetTextAsync(cancellationToken).ConfigureAwait(false)) : NewLineOf(existing);
        if (text.Split('\n').Any(line => line.Contains('"' + id + ':', StringComparison.Ordinal) && line.Contains("Target = \"" + target + '"', StringComparison.Ordinal)))
            throw new InvalidOperationException($"{FileName} already suppresses {id} in {symbol.ToDisplayString()}.");
        var name = existing is null || text.Contains("using System.Diagnostics.CodeAnalysis;", StringComparison.Ordinal) ? "SuppressMessage" : "System.Diagnostics.CodeAnalysis.SuppressMessage";
        var attribute = $"[assembly: {name}({Literal(category)}, {Literal(id + ":" + title)}, Justification = \"<Pending>\", Scope = \"{scope}\", Target = {Literal(target)})]";
        string insert;
        if (existing is null) insert = string.Join(newLine, HeaderLines) + attribute + newLine;
        else insert = (text.Length > 0 && !text.EndsWith('\n') ? newLine : "") + attribute + newLine;
        var before = existing ?? SourceText.From("", Encoding.UTF8);
        TextChange change = new(new TextSpan(before.Length, 0), insert);
        return new(path, existing, before.WithChanges(change), [change]);
    }

    /// <summary>The declaration a suppression names for a node: the member or type around it, the field for one of several declared together.</summary>
    internal static ISymbol? TargetOf(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        foreach (var ancestor in node.AncestorsAndSelf())
        {
            ISymbol? symbol = ancestor switch
            {
                VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } variable => model.GetDeclaredSymbol(variable, cancellationToken),
                BaseFieldDeclarationSyntax field when field.Declaration.Variables.Count > 0 => model.GetDeclaredSymbol(field.Declaration.Variables[0], cancellationToken),
                // An accessor, a local function or a lambda is part of the member that holds it.
                AccessorDeclarationSyntax or AccessorListSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or GlobalStatementSyntax => null,
                MemberDeclarationSyntax or BaseNamespaceDeclarationSyntax => model.GetDeclaredSymbol(ancestor, cancellationToken),
                _ => null,
            };
            if (symbol is not null && symbol.GetDocumentationCommentId() is not null) return symbol;
        }
        return null;
    }

    // The token, comment or interpolated string that runs across the start of the line at `position`, if one does.
    private static TextSpan? Straddling(SyntaxNode root, int position)
    {
        var token = root.FindToken(position);
        if (token.Span.Start < position && position < token.Span.End) return token.Span;
        foreach (var node in token.Parent?.AncestorsAndSelf() ?? [])
            if (node is InterpolatedStringExpressionSyntax && node.Span.Start < position && position < node.Span.End) return node.Span;
        var trivia = root.FindTrivia(position);
        if (trivia.FullSpan.Start < position && position < trivia.FullSpan.End
            && trivia.Kind() is SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia or SyntaxKind.MultiLineCommentTrivia)
            return trivia.FullSpan;
        return null;
    }

    private static int LeadingWhitespace(SourceText text, TextLine line)
    {
        var count = 0;
        while (line.Start + count < line.End && text[line.Start + count] is ' ' or '\t') count++;
        return count;
    }

    private static string NewLineOf(SourceText text)
    {
        foreach (var line in text.Lines)
            if (line.EndIncludingLineBreak > line.End) return text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
        return Environment.NewLine;
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
}
