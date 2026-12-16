using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    // What a project's tests were when it was in this state. A project in another state is read again as a whole.
    private readonly Dictionary<string, (VersionStamp Declarations, VersionStamp Text, TestMethodEntry[] Tests)> _tests = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<TestMethodEntry>> GetTestsAsync(CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return [];
        var tests = new List<TestMethodEntry>();
        // A project that targets several frameworks is loaded once for each, and its tests are the same methods.
        foreach (var project in solution.Projects.Where(project => project.FilePath is not null && project.Language == LanguageNames.CSharp).DistinctBy(project => project.FilePath, StringComparer.OrdinalIgnoreCase))
            if (TestMethods.HasFramework(project)) tests.AddRange(await TestsOfAsync(project, cancellationToken).ConfigureAwait(false));
        return tests;
    }

    private async Task<TestMethodEntry[]> TestsOfAsync(Project project, CancellationToken cancellationToken)
    {
        var path = project.FilePath!;
        var declarations = await project.GetDependentSemanticVersionAsync(cancellationToken).ConfigureAwait(false);
        var edited = await project.GetLatestDocumentVersionAsync(cancellationToken).ConfigureAwait(false);
        lock (_tests) if (_tests.TryGetValue(path, out var known) && known.Declarations == declarations && known.Text == edited) return known.Tests;
        var tests = new List<TestMethodEntry>();
        foreach (var document in project.Documents.Where(document => document.FilePath is { } file && !IsGenerated(file)))
        {
            if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) continue;
            // A class has tests because a method has an attribute or because a base class does; nothing else needs to be looked at.
            var classes = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax).OfType<TypeDeclarationSyntax>()
                .Where(type => type.BaseList is not null || type.Members.Any(member => member is MethodDeclarationSyntax { AttributeLists.Count: > 0 })).ToArray();
            if (classes.Length == 0 || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) continue;
            foreach (var declaration in classes)
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type) continue;
                // Each part of a partial class lists what it declares, and the first one also what the class inherits.
                bool first = type.DeclaringSyntaxReferences[0].SyntaxTree == root.SyntaxTree && type.DeclaringSyntaxReferences[0].Span == declaration.Span;
                foreach (var method in TestMethods.All(type))
                {
                    bool own = SymbolEqualityComparer.Default.Equals(method.ContainingType, type);
                    if (own ? !declaration.Span.Contains(method.Locations[0].SourceSpan) || method.Locations[0].SourceTree != root.SyntaxTree : !first) continue;
                    var place = method.Locations[0].GetLineSpan();
                    var whole = method.DeclaringSyntaxReferences[0] is { } reference ? reference.SyntaxTree.GetLineSpan(reference.Span, cancellationToken) : place;
                    tests.Add(new(path, TestMethods.FullName(type), method.Name, place.Path, place.StartLinePosition.Line + 1, place.StartLinePosition.Character + 1,
                        whole.StartLinePosition.Line + 1, whole.EndLinePosition.Line + 1));
                }
            }
        }
        // Overloads are one name to a runner.
        var found = tests.DistinctBy(test => (test.ClassName, test.Method)).ToArray();
        lock (_tests) _tests[path] = (declarations, edited, found);
        return found;
    }
}
