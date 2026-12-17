using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>The base types, interfaces and derived types of the type at a position of a C# or XAML file, or of the type a request's id names.</summary>
    public async Task<TypeHierarchyResult> GetTypeHierarchyAsync(TypeHierarchyRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var subject = await HierarchySubjectAsync(request, forBase: false, cancellationToken).ConfigureAwait(false);
        if (subject.Symbol is not INamedTypeSymbol type) return new("", null, [], Status: subject.Status);
        var hierarchy = await TypeHierarchy.BuildAsync(type, subject.Solution!, cancellationToken).ConfigureAwait(false);
        var nodes = new List<TypeHierarchyNode>(hierarchy.Nodes.Count);
        foreach (var node in hierarchy.Nodes)
        {
            var name = TypeHierarchy.Display(node.Type);
            var location = await DeclarationAsync(node.Type, subject.Solution!, name, cancellationToken).ConfigureAwait(false);
            nodes.Add(new(name, TypeHierarchy.IdOf(node.Type), TypeHierarchy.KindOf(node.Type), node.Relation, node.Depth, node.Parent, location,
                location is null ? node.Type.ContainingAssembly?.Name : null, node.Members.Select(TypeHierarchy.DisplayMember).Distinct(StringComparer.Ordinal).ToArray()));
        }
        if (subject.XamlProject is { } project) lock (_gate) if (!IsCurrentXamlProject(project)) return new("", null, [], Status: "Project types changed; ask for the type hierarchy again.");
        return new(TypeHierarchy.Display(hierarchy.Type), TypeHierarchy.IdOf(hierarchy.Type), nodes, hierarchy.Truncated);
    }

    /// <summary>What the member or type at a position overrides, implements or derives from, nearest first.</summary>
    public async Task<BaseTargetsResult> FindBasesAsync(TypeHierarchyRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var subject = await HierarchySubjectAsync(request, forBase: true, cancellationToken).ConfigureAwait(false);
        if (subject.Symbol is not { } symbol) return new("", [], subject.Status);
        var display = TypeHierarchy.DisplayTarget(symbol);
        var bases = TypeHierarchy.BasesOf(symbol);
        if (bases.Count == 0)
            return new(display, [], symbol is INamedTypeSymbol type
                ? type.TypeKind == TypeKind.Interface ? $"{display} does not extend another interface." : $"{display} has no base type."
                : $"{display} does not override or implement another member.");
        var targets = new List<BaseTarget>(bases.Count);
        foreach (var found in bases)
        {
            var name = TypeHierarchy.DisplayTarget(found);
            var location = await DeclarationAsync(found, subject.Solution!, name, cancellationToken).ConfigureAwait(false);
            targets.Add(new(name, location, location is null ? found.ContainingAssembly?.Name : null));
        }
        if (subject.XamlProject is { } project) lock (_gate) if (!IsCurrentXamlProject(project)) return new("", [], "Project types changed; go to base again.");
        return new(display, targets);
    }

    private sealed record HierarchySubject(ISymbol? Symbol, Solution? Solution, string? Status, Project? XamlProject = null);

    private async Task<HierarchySubject> HierarchySubjectAsync(TypeHierarchyRequest request, bool forBase, CancellationToken cancellationToken)
    {
        if (request.TypeId is { Length: > 0 } id)
        {
            Solution solution;
            lock (_gate) solution = RequireSolution();
            var type = await TypeHierarchy.FromIdAsync(solution, id, cancellationToken).ConfigureAwait(false);
            return type is null ? new(null, null, "That type is no longer in the workspace.") : new(type, solution, null);
        }
        if (request.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            if (request.Text is not { } text) return new(null, null, "The XAML text was not sent with the request.");
            ValidatePosition(request.Position, text.Length);
            var (project, status) = GetXamlProject(request.Path, request.ProjectPath);
            if (project is null) return new(null, null, status);
            if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation) return new(null, null, "The project's type information is unavailable.");
            var type = TypeHierarchy.TypeAtXaml(text, request.Position, compilation, cancellationToken);
            return type is null ? new(null, null, "Put the caret on an element whose type is known.") : new(type, project.Solution, null, project);
        }
        var document = await GetNavigationDocumentAsync(request.Path, request.Version, cancellationToken).ConfigureAwait(false);
        var symbol = forBase
            ? await TypeHierarchy.BaseSubjectAsync(document, request.Position, cancellationToken).ConfigureAwait(false)
            : await TypeHierarchy.TypeAtAsync(document, request.Position, cancellationToken).ConfigureAwait(false);
        return symbol is null
            ? new(null, null, forBase ? "Put the caret on a type or member, or inside one." : "Put the caret on a type, or on or inside one of its members.")
            : new(symbol, document.Project.Solution, null);
    }

    /// <summary>Where a type or member of a hierarchy is declared, in source; one read from an assembly is matched to its source in the solution when there is one.</summary>
    private static async Task<SourceLocation?> DeclarationAsync(ISymbol symbol, Solution solution, string display, CancellationToken cancellationToken)
    {
        var source = await SymbolFinder.FindSourceDefinitionAsync(symbol.OriginalDefinition, solution, cancellationToken).ConfigureAwait(false) ?? symbol.OriginalDefinition;
        if (TypeHierarchy.DeclarationOf(source, solution) is not { } declaration) return null;
        var location = await ToLocationAsync(declaration, display, cancellationToken).ConfigureAwait(false);
        return declaration.SourceTree is { } tree && solution.GetDocument(tree)?.Project is { } project
            ? location with { ProjectPath = project.FilePath, ProjectName = project.Name } : location;
    }
}
