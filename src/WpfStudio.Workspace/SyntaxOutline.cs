using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>What a C# file's syntax alone says: what it declares, and which piece of code surrounds which.</summary>
internal static class SyntaxOutline
{
    // ------------------------------------------------------------------ Selection

    /// <summary>The pieces of code that hold more than a selection does, smallest first. Each one holds the one before it.</summary>
    public static IReadOnlyList<TextSpan> Around(SyntaxNode root, TextSpan selection)
    {
        if (root.FullSpan.IsEmpty) return [];
        var spans = new SortedSet<TextSpan>(Comparer<TextSpan>.Create((first, second) => first.Length != second.Length ? first.Length.CompareTo(second.Length) : first.Start.CompareTo(second.Start)));
        void Add(TextSpan span)
        {
            if (span.Contains(selection) && span.Length > selection.Length) spans.Add(span);
        }

        var trivia = root.FindTrivia(selection.Start, findInsideTrivia: false);
        if (trivia.RawKind != 0 && !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia) && trivia.Span.Contains(selection.Start))
        {
            // A documentation comment begins after its first slashes, where its syntax does.
            var comment = trivia.HasStructure ? TextSpan.FromBounds(trivia.Span.Start, trivia.Span.End - TrailingBreak(trivia)) : trivia.Span;
            Add(comment);
            Add(CommentBlock(trivia, comment));
        }

        var token = root.FindToken(selection.Start);
        // With nothing selected, the caret rests after a name as often as before or inside it.
        if (selection.IsEmpty && token.SpanStart >= selection.Start && token.GetPreviousToken() is { RawKind: not 0 } previous && previous.Span.End == selection.Start
            && (previous.IsKind(SyntaxKind.IdentifierToken) || previous.IsKeyword() || previous.Value is not null || token.SpanStart > selection.Start)) token = previous;
        Add(token.Span);
        if (Quoted(token) is { } content) Add(content);

        for (SyntaxNode? node = token.Parent; node is not null; node = node.Parent ?? (node as StructuredTriviaSyntax)?.ParentTrivia.Token.Parent)
        {
            Add(node.Span);
            if (Inside(node) is { } inside) Add(inside);
            // A declaration's comment goes with it.
            if (node is MemberDeclarationSyntax or LocalFunctionStatementSyntax or EnumMemberDeclarationSyntax
                && node.GetLeadingTrivia().SkipWhile(item => !item.HasStructure && !IsComment(item)).FirstOrDefault() is { RawKind: not 0 } documentation)
                Add(TextSpan.FromBounds(documentation.FullSpan.Start, node.Span.End));
        }

        // Pieces that cross each other cannot both be steps: what was grown to has to stay selected.
        var steps = new List<TextSpan>();
        foreach (var span in spans) if (steps.Count == 0 || span.Contains(steps[^1])) steps.Add(span);
        return steps;
    }

    /// <summary>What stands between a construct's brackets, without the space around it.</summary>
    private static TextSpan? Inside(SyntaxNode node) => node switch
    {
        BlockSyntax block => Span(block.Statements),
        TypeDeclarationSyntax type => Span(type.Members),
        EnumDeclarationSyntax declaration => Span(declaration.Members),
        NamespaceDeclarationSyntax ns => Span(ns.Members),
        ArgumentListSyntax list => Span(list.Arguments),
        BracketedArgumentListSyntax list => Span(list.Arguments),
        ParameterListSyntax list => Span(list.Parameters),
        TypeArgumentListSyntax list => Span(list.Arguments),
        AttributeListSyntax list => Span(list.Attributes),
        InitializerExpressionSyntax initializer => Span(initializer.Expressions),
        CollectionExpressionSyntax collection => Span(collection.Elements),
        AnonymousObjectCreationExpressionSyntax anonymous => Span(anonymous.Initializers),
        SwitchStatementSyntax statement => Span(statement.Sections),
        SwitchSectionSyntax section => Span(section.Statements),
        SwitchExpressionSyntax expression => Span(expression.Arms),
        InterpolatedStringExpressionSyntax text => Span(text.Contents),
        InterpolationSyntax hole => hole.Expression.Span,
        AccessorListSyntax accessors => Span(accessors.Accessors),
        _ => null
    };

    private static TextSpan? Span<T>(SyntaxList<T> list) where T : SyntaxNode => list.Count == 0 ? null : TextSpan.FromBounds(list[0].SpanStart, list[^1].Span.End);
    private static TextSpan? Span<T>(SeparatedSyntaxList<T> list) where T : SyntaxNode => list.Count == 0 ? null : TextSpan.FromBounds(list[0].SpanStart, list[^1].Span.End);

    private static TextSpan? Quoted(SyntaxToken token)
    {
        if (!token.IsKind(SyntaxKind.StringLiteralToken) && !token.IsKind(SyntaxKind.CharacterLiteralToken) && !token.IsKind(SyntaxKind.Utf8StringLiteralToken)) return null;
        char quote = token.IsKind(SyntaxKind.CharacterLiteralToken) ? '\'' : '"';
        int first = token.Text.IndexOf(quote) + 1, last = token.Text.LastIndexOf(quote);
        return last > first ? TextSpan.FromBounds(token.SpanStart + first, token.SpanStart + last) : null;
    }

    private static bool IsComment(SyntaxTrivia trivia) => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    // The syntax of a /// comment includes the break that ends its last line.
    private static int TrailingBreak(SyntaxTrivia trivia)
    {
        var text = trivia.ToFullString();
        return text.Length - text.TrimEnd('\r', '\n').Length;
    }

    /// <summary>The comment lines directly above and below one, which are one text to whoever reads them.</summary>
    private static TextSpan CommentBlock(SyntaxTrivia trivia, TextSpan comment)
    {
        if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)) return comment;
        var list = trivia.Token.LeadingTrivia.IndexOf(trivia) >= 0 ? trivia.Token.LeadingTrivia : trivia.Token.TrailingTrivia;
        int at = list.IndexOf(trivia);
        int start = comment.Start, end = comment.End;
        for (int i = at - 1, breaks = 0; i >= 0 && breaks < 2; i--)
            if (list[i].IsKind(SyntaxKind.EndOfLineTrivia)) breaks++;
            else if (list[i].IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                start = list[i].SpanStart;
                breaks = 0;
            }
            else if (!list[i].IsKind(SyntaxKind.WhitespaceTrivia)) break;
        for (int i = at + 1, breaks = 0; i < list.Count && breaks < 2; i++)
            if (list[i].IsKind(SyntaxKind.EndOfLineTrivia)) breaks++;
            else if (list[i].IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                end = list[i].Span.End;
                breaks = 0;
            }
            else if (!list[i].IsKind(SyntaxKind.WhitespaceTrivia)) break;
        return TextSpan.FromBounds(start, end);
    }

    // ------------------------------------------------------------------ Declarations

    private const int MaximumDeclarations = 5000;
    /// <summary>The name and kind of the entry that stands for a program's top-level statements.</summary>
    public const string TopLevelStatements = "Top-level statements", TopLevelKind = "Top-level";

    public static IReadOnlyList<OutlineEntry> Declarations(SyntaxNode root, CancellationToken cancellationToken)
    {
        var entries = new List<OutlineEntry>();
        // A program's top-level statements are one place in it, and the local functions among them its members.
        if (root is CompilationUnitSyntax unit && unit.Members.OfType<GlobalStatementSyntax>().ToArray() is { Length: > 0 } statements)
        {
            var first = statements[0].GetLocation().GetLineSpan().StartLinePosition;
            entries.Add(new(TopLevelStatements, TopLevelKind, null, null, statements[0].SpanStart, statements[^1].Span.End, first.Line + 1, first.Character + 1));
        }
        foreach (var node in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax or GlobalStatementSyntax))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= MaximumDeclarations) break;
            switch (node)
            {
                case TypeDeclarationSyntax type:
                    Add(type.Identifier, type.Identifier.Text + type.TypeParameterList, Kind(type), null);
                    break;
                case EnumDeclarationSyntax type:
                    Add(type.Identifier, type.Identifier.Text, "Enum", null);
                    break;
                case DelegateDeclarationSyntax type:
                    Add(type.Identifier, type.Identifier.Text + type.TypeParameterList + Parameters(type.ParameterList), "Delegate", type.ReturnType);
                    break;
                case EnumMemberDeclarationSyntax member:
                    Add(member.Identifier, member.Identifier.Text, "Enum member", null);
                    break;
                case MethodDeclarationSyntax member:
                    Add(member.Identifier, member.Identifier.Text + member.TypeParameterList + Parameters(member.ParameterList), "Method", member.ReturnType);
                    break;
                case ConstructorDeclarationSyntax member:
                    Add(member.Identifier, member.Identifier.Text + Parameters(member.ParameterList), "Constructor", null);
                    break;
                case LocalFunctionStatementSyntax member when member.Parent is GlobalStatementSyntax:
                    Add(member.Identifier, member.Identifier.Text + member.TypeParameterList + Parameters(member.ParameterList), "Method", member.ReturnType);
                    break;
                case DestructorDeclarationSyntax member:
                    Add(member.Identifier, "~" + member.Identifier.Text + "()", "Method", null);
                    break;
                case PropertyDeclarationSyntax member:
                    Add(member.Identifier, member.Identifier.Text, "Property", member.Type);
                    break;
                case IndexerDeclarationSyntax member:
                    Add(member.ThisKeyword, "this" + Parameters(member.ParameterList), "Property", member.Type);
                    break;
                case EventDeclarationSyntax member:
                    Add(member.Identifier, member.Identifier.Text, "Event", member.Type);
                    break;
                case OperatorDeclarationSyntax member:
                    Add(member.OperatorToken, "operator " + member.OperatorToken.Text + Parameters(member.ParameterList), "Method", member.ReturnType);
                    break;
                case ConversionOperatorDeclarationSyntax member:
                    Add(member.Type.GetFirstToken(), "operator " + Compact(member.Type) + Parameters(member.ParameterList), "Method", member.Type);
                    break;
                case BaseFieldDeclarationSyntax field:
                    var kind = field is EventFieldDeclarationSyntax ? "Event" : field.Modifiers.Any(SyntaxKind.ConstKeyword) ? "Constant" : "Field";
                    foreach (var variable in field.Declaration.Variables) Add(variable.Identifier, variable.Identifier.Text, kind, field.Declaration.Type);
                    break;
            }
            void Add(SyntaxToken name, string display, string kind, TypeSyntax? type)
            {
                var place = name.GetLocation().GetLineSpan().StartLinePosition;
                var containers = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().Select(container => container.Identifier.Text).Reverse().ToArray();
                var namespaces = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(container => container.Name.ToString()).Reverse().ToArray();
                entries.Add(new(display, kind, type is null ? null : Compact(type), containers.Length == 0 ? null : string.Join('.', containers), node.SpanStart, node.Span.End, place.Line + 1, place.Character + 1,
                    namespaces.Length == 0 ? null : string.Join('.', namespaces)));
            }
        }
        return entries;
    }

    private static string Kind(TypeDeclarationSyntax type) => type switch
    {
        RecordDeclarationSyntax => "Record", InterfaceDeclarationSyntax => "Interface", StructDeclarationSyntax => "Struct", _ => "Class"
    };

    private static string Parameters(BaseParameterListSyntax? list)
    {
        if (list is null) return "";
        var parameters = string.Join(", ", list.Parameters.Select(parameter => parameter.Type is null ? parameter.Identifier.Text : Compact(parameter.Type) + " " + parameter.Identifier.Text));
        return list is BracketedParameterListSyntax ? $"[{parameters}]" : $"({parameters})";
    }

    private static string Compact(SyntaxNode node) => node.ToString() is var text && text.AsSpan().IndexOfAny('\r', '\n') < 0 ? text : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
