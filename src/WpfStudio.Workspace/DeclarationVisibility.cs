using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace;

/// <summary>Tells whether another project can notice that a file now declares something else.</summary>
internal static class DeclarationVisibility
{
    /// <summary>False when the two differ only in what is inside members and in declarations nothing outside their own class can depend on.</summary>
    public static bool IsSeenByOtherProjects(SyntaxNode before, SyntaxNode after)
    {
        var remover = new PrivateMemberRemover();
        return !SyntaxFactory.AreEquivalent(remover.Visit(before), remover.Visit(after), topLevel: true);
    }

    /// <summary>
    /// Leaves out the private members of classes. What stays although it is private: constructors, because declaring one takes the
    /// public default constructor away; constants and enums, because a public constant may be computed from them; anything with an
    /// attribute and everything in a partial class, because a source generator may make something public of it; and all of a struct,
    /// whose fields decide how others may use it.
    /// </summary>
    private sealed class PrivateMemberRemover : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node) => base.VisitClassDeclaration(
            node.Modifiers.Any(SyntaxKind.PartialKeyword) ? node : node.WithMembers(SyntaxFactory.List(node.Members.Where(member => !IsPrivate(member)))));

        private static bool IsPrivate(MemberDeclarationSyntax member) => member.AttributeLists.Count == 0
            && member is not (BaseMethodDeclarationSyntax and not MethodDeclarationSyntax)
            && member is not (MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or BasePropertyDeclarationSyntax { ExplicitInterfaceSpecifier: not null })
            && !member.Modifiers.Any(modifier => modifier.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword)
            && !member.DescendantNodesAndSelf(node => node is TypeDeclarationSyntax)
                .Any(node => node is EnumDeclarationSyntax || node is FieldDeclarationSyntax field && field.Modifiers.Any(SyntaxKind.ConstKeyword));
    }
}
