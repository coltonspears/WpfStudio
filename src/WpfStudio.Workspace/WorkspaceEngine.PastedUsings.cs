using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>What code copied from one file needs to compile in another: the usings that its short names rely on.</summary>
public sealed partial class WorkspaceEngine
{
    public async Task<IReadOnlyList<string>> GetUsedNamespacesAsync(SyntaxRequest request, CancellationToken cancellationToken)
    {
        ValidatePosition(request.Start, request.Text.Length);
        if (await SemanticsOfAsync(request.Path, request.Text, cancellationToken).ConfigureAwait(false) is not { } model) return [];
        var root = await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        var span = new TextSpan(request.Start, Math.Clamp(request.Length, 0, request.Text.Length - request.Start));
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var node in root.DescendantNodes(span))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!span.Contains(node.Span)) continue;
            // A query calls the extension methods of System.Linq without naming one.
            if (node is QueryExpressionSyntax) used.Add("System.Linq");
            else if (node is SimpleNameSyntax name && NamespaceOf(name) is { } found) used.Add(found);
        }
        return [.. used];

        string? NamespaceOf(SimpleNameSyntax name)
        {
            if (model.GetAliasInfo(name, cancellationToken) is not null) return null;
            var info = model.GetSymbolInfo(name, cancellationToken);
            var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
            if (symbol is IMethodSymbol { ReducedFrom: { } extension }) return FullName(extension.ContainingNamespace);
            // Only the first part of a.b.C is looked up by its short name, and only a type can need a using there.
            if (name.Parent is QualifiedNameSyntax qualified && qualified.Right == name || name.Parent is MemberAccessExpressionSyntax access && access.Name == name
                || name.Parent is AliasQualifiedNameSyntax or MemberBindingExpressionSyntax) return null;
            var type = symbol as INamedTypeSymbol ?? (symbol as IMethodSymbol is { MethodKind: MethodKind.Constructor } constructor ? constructor.ContainingType : null);
            if (type is not { ContainingType: null, TypeKind: not TypeKind.Error }) return null;
            // A type that is copied with the code brings its own namespace.
            if (type.DeclaringSyntaxReferences.Any(declaration => declaration.SyntaxTree == model.SyntaxTree && span.Contains(declaration.Span))) return null;
            return FullName(type.ContainingNamespace);
        }

        static string? FullName(INamespaceSymbol? space) => space is null or { IsGlobalNamespace: true } ? null : space.ToDisplayString();
    }

    public async Task<IReadOnlyList<string>> GetMissingUsingsAsync(MissingUsingsRequest request, CancellationToken cancellationToken)
    {
        ValidatePosition(request.Position, request.Text.Length);
        if (request.Namespaces.Count == 0 || await SemanticsOfAsync(request.Path, request.Text, cancellationToken).ConfigureAwait(false) is not { } model) return [];
        var usable = new HashSet<string>(StringComparer.Ordinal);
        // The project's global usings are among the scopes, as are those of the namespace around the position.
        foreach (var scope in model.GetImportScopes(request.Position, cancellationToken))
            usable.UnionWith(scope.Imports.Select(import => import.NamespaceOrType).OfType<INamespaceSymbol>().Select(space => space.ToDisplayString()));
        // Code in A.B sees the types of A.B and of A.
        for (var around = model.GetEnclosingSymbol(request.Position, cancellationToken)?.ContainingNamespace ?? EnclosingNamespace(); around is { IsGlobalNamespace: false }; around = around.ContainingNamespace)
            usable.Add(around.ToDisplayString());
        return [.. request.Namespaces.Where(space => !usable.Contains(space) && Exists(space))];

        INamespaceSymbol? EnclosingNamespace() => model.GetEnclosingSymbol(request.Position, cancellationToken) as INamespaceSymbol;

        // A using for what the project does not reference would only be another error.
        bool Exists(string space)
        {
            INamespaceSymbol? found = model.Compilation.GlobalNamespace;
            foreach (var part in space.Split('.'))
            {
                found = found.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
                if (found is null) return false;
            }
            return true;
        }
    }

    /// <summary>What a text means as the content of a project's file, whether or not the file holds it now. Null for a file outside the projects.</summary>
    private async Task<SemanticModel?> SemanticsOfAsync(string path, string text, CancellationToken cancellationToken)
    {
        path = Path.GetFullPath(path);
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Document? document;
        lock (_gate)
            document = !IsGenerated(path) && CurrentSolution is { } solution && solution.GetDocumentIdsWithFilePath(path).FirstOrDefault() is { } id ? solution.GetDocument(id) : null;
        if (document is null) return null;
        if (!(await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ContentEquals(SourceText.From(text)))
            document = document.WithText(SourceText.From(text));
        return await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
    }
}
