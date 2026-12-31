using Microsoft.CodeAnalysis;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>
    /// The projects whose compiler errors a rename must not add to: every project it edits and every project that depends on one.
    /// Compiling each of them twice is most of a rename's time, and for a local variable or a private member of a class most of
    /// those projects cannot see what was renamed. So a dependent project is left out when the rename edits nothing another
    /// project can notice, as <see cref="DeclarationVisibility"/> decides for the errors of closed files, and none of its files
    /// has any of <paramref name="names"/> in it. A project only finds a member it cannot see by its name, and then reports it as
    /// inaccessible, an error whose wording the rename changes; with neither name in it, its compilation cannot change. A local
    /// variable is not found from another project even so: for one, <paramref name="names"/> is empty. When it is null, every
    /// dependent project is checked.
    /// </summary>
    internal static async Task<IReadOnlyCollection<ProjectId>> RenameCheckedProjectsAsync(Solution before, Solution after,
        IReadOnlyCollection<string>? names, CancellationToken token)
    {
        var changes = after.GetChanges(before).GetProjectChanges().ToArray();
        var affected = changes.Select(change => change.NewProject.Id).ToHashSet();
        var graph = after.GetProjectDependencyGraph();
        var unseen = new HashSet<ProjectId>();
        foreach (var change in changes)
        {
            var dependents = graph.GetProjectsThatTransitivelyDependOnThisProject(change.ProjectId);
            if (names is not null && !await IsSeenByOtherProjectsAsync(change, token).ConfigureAwait(false)) unseen.UnionWith(dependents);
            else affected.UnionWith(dependents);
        }
        foreach (var id in unseen.Where(id => !affected.Contains(id)).ToArray())
            if (after.GetProject(id) is not { } project || await MentionsAnyAsync(project, names!, token).ConfigureAwait(false)) affected.Add(id);
        return affected;
    }

    /// <summary>
    /// A name that no XAML, resource key or generated member can hold, so that a rename has nothing to warn about: a local, a parameter,
    /// or a private field or method. One with an attribute may have a property or command generated from its name.
    /// </summary>
    internal static bool IsOnlyNamedInCode(ISymbol symbol) => IsLocalToABody(symbol) || symbol is IParameterSymbol
        || symbol is IFieldSymbol or IMethodSymbol && symbol.DeclaredAccessibility == Accessibility.Private && symbol.GetAttributes().IsEmpty;

    /// <summary>A local variable, local function, label or range variable, or a parameter of a lambda or local function: nothing outside its body can name it.</summary>
    internal static bool IsLocalToABody(ISymbol symbol) => symbol switch
    {
        ILocalSymbol or ILabelSymbol or IRangeVariableSymbol or IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction } => true,
        IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction } } => true,
        _ => false,
    };

    /// <summary>False when the change only edits C# documents, and in none of them anything another project can see.</summary>
    private static async Task<bool> IsSeenByOtherProjectsAsync(ProjectChanges change, CancellationToken token)
    {
        if (change.NewProject.Language != LanguageNames.CSharp
            || !Equals(change.OldProject.CompilationOptions, change.NewProject.CompilationOptions)
            || !Equals(change.OldProject.ParseOptions, change.NewProject.ParseOptions)
            || change.GetAddedDocuments().Any() || change.GetRemovedDocuments().Any()
            || change.GetAddedAdditionalDocuments().Any() || change.GetRemovedAdditionalDocuments().Any() || change.GetChangedAdditionalDocuments().Any()
            || change.GetAddedAnalyzerConfigDocuments().Any() || change.GetRemovedAnalyzerConfigDocuments().Any() || change.GetChangedAnalyzerConfigDocuments().Any()
            || change.GetAddedProjectReferences().Any() || change.GetRemovedProjectReferences().Any()
            || change.GetAddedMetadataReferences().Any() || change.GetRemovedMetadataReferences().Any()
            || change.GetAddedAnalyzerReferences().Any() || change.GetRemovedAnalyzerReferences().Any())
            return true;
        foreach (var id in change.GetChangedDocuments())
        {
            token.ThrowIfCancellationRequested();
            if (change.OldProject.GetDocument(id) is not { } old || change.NewProject.GetDocument(id) is not { } now
                || await old.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } oldRoot
                || await now.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } newRoot
                || DeclarationVisibility.IsSeenByOtherProjects(oldRoot, newRoot))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a document or additional file of the project may name one of the names: it has one anywhere in its text, or a
    /// Unicode escape, with which C# can spell any identifier (<c>\u005fcount</c> is <c>_count</c>). The verbatim prefix needs
    /// nothing more: <c>@_count</c> has <c>_count</c> in it.
    /// </summary>
    private static async Task<bool> MentionsAnyAsync(Project project, IReadOnlyCollection<string> names, CancellationToken token)
    {
        foreach (var document in project.Documents.Concat(project.AdditionalDocuments))
        {
            token.ThrowIfCancellationRequested();
            string text = (await document.GetTextAsync(token).ConfigureAwait(false)).ToString();
            if (names.Any(name => text.Contains(name, StringComparison.Ordinal))
                || text.Contains("\\u", StringComparison.Ordinal) || text.Contains("\\U", StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
