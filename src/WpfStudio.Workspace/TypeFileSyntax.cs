using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace;

/// <summary>
/// The syntax and text questions the type-file refactorings share: which declarations are types, what a file is named after, where
/// lines start and end, and which comment at the top of a file is its header rather than the first type's own comment.
/// </summary>
public static class TypeFileSyntax
{
    public static bool IsType(SyntaxNode node) => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;

    /// <summary>A type declared directly in the file or in a namespace, not inside another type.</summary>
    public static bool IsTopLevel(MemberDeclarationSyntax type) => type.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax;

    public static SyntaxToken Identifier(MemberDeclarationSyntax type) => type switch
    {
        BaseTypeDeclarationSyntax declared => declared.Identifier,
        DelegateDeclarationSyntax @delegate => @delegate.Identifier,
        _ => default
    };

    public static string Name(MemberDeclarationSyntax type) => Identifier(type).ValueText;

    public static IReadOnlyList<string> TypeParameters(MemberDeclarationSyntax type) => (type switch
    {
        TypeDeclarationSyntax declared => declared.TypeParameterList,
        DelegateDeclarationSyntax @delegate => @delegate.TypeParameterList,
        _ => null
    })?.Parameters.Select(parameter => parameter.Identifier.ValueText).ToArray() ?? [];

    /// <summary>The types declared in the file and its namespaces, in order; types nested in them are left out.</summary>
    public static IReadOnlyList<MemberDeclarationSyntax> TopLevelTypes(SyntaxNode root) =>
        root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<MemberDeclarationSyntax>().Where(member => IsType(member) && IsTopLevel(member)).ToArray();

    /// <summary>The innermost type declaration around a position, attributes and documentation comment included.</summary>
    public static MemberDeclarationSyntax? TypeAt(SyntaxNode root, int position)
    {
        if (root.FullSpan.Length == 0) return null;
        var token = root.FindToken(Math.Clamp(position, 0, root.FullSpan.End - 1));
        // At the very end of a declaration the caret sits after its closing brace, on the token that follows.
        if (position > 0 && position == token.FullSpan.Start && token.GetPreviousToken() is { RawKind: not 0 } previous && previous.Span.End == position) token = previous;
        return token.Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault(IsType);
    }

    /// <summary>The file name a type is named after: "Customer" for Customer.cs, and "View.xaml" for the code-behind View.xaml.cs.</summary>
    public static string FileStem(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>The file name a type is written to: its name, or with its type parameters in braces when the plain name is taken.</summary>
    public static string FileName(string name, IReadOnlyList<string> typeParameters, bool braces) =>
        braces && typeParameters.Count > 0 ? $"{name}{{{string.Join(',', typeParameters)}}}.cs" : name + ".cs";

    public static string LineEnding(string text)
    {
        var newline = text.IndexOf('\n', StringComparison.Ordinal);
        return newline > 0 && text[newline - 1] == '\r' ? "\r\n" : "\n";
    }

    public static int LineStart(string text, int position) => position <= 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;

    /// <summary>Just after the line break that ends the line holding <paramref name="position"/>, or the end of the text.</summary>
    public static int LineEnd(string text, int position)
    {
        if (position >= text.Length) return text.Length;
        var newline = text.IndexOf('\n', position);
        return newline < 0 ? text.Length : newline + 1;
    }

    public static bool IsBlank(string text, int start, int end)
    {
        for (var index = start; index < end; index++)
            if (!char.IsWhiteSpace(text[index])) return false;
        return true;
    }

    /// <summary>
    /// Where the file's header comment ends: the comment lines at the very top, before any directive, with the line break after them.
    /// A comment that runs straight into a type declaration is that type's comment, not a header, unless a blank line separates them.
    /// 0 when the file has no header.
    /// </summary>
    public static int HeaderEnd(CompilationUnitSyntax root, string text)
    {
        var first = root.GetFirstToken(includeZeroWidth: true);
        var lastComment = -1;
        foreach (var trivia in first.LeadingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)) lastComment = trivia.Span.End;
            else if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia)) break;
        }
        if (lastComment < 0) return 0;
        var end = LineEnd(text, lastComment);
        var opensType = first.Parent?.AncestorsAndSelf().Any(IsType) == true;
        if (opensType)
        {
            // A blank line must follow; otherwise the comment documents the type below it.
            var next = LineEnd(text, end);
            if (end >= text.Length || !IsBlank(text, end, next)) return 0;
        }
        return end;
    }

    /// <summary>The using directives of a file in document order: those of the file, then those of each namespace.</summary>
    public static IReadOnlyList<UsingDirectiveSyntax> Usings(SyntaxNode root) =>
        root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().ToArray();

    /// <summary>The namespace declarations around a node, outermost first.</summary>
    public static IReadOnlyList<BaseNamespaceDeclarationSyntax> Namespaces(SyntaxNode node) =>
        node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().ToArray();

    /// <summary>The text of a line from its start up to <paramref name="position"/> when that is only indentation; empty otherwise.</summary>
    public static string Indentation(string text, int position)
    {
        var start = LineStart(text, position);
        return IsBlank(text, start, position) ? text[start..position] : "";
    }
}
