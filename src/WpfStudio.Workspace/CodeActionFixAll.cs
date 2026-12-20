using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;

namespace WpfStudio.Workspace;

/// <summary>
/// "Fix all in document", "…in project" and "…in solution" for a code fix whose provider has a <see cref="FixAllProvider"/>: the same
/// fix (the one with the same equivalence key) for every diagnostic with its id in that scope. Listing them costs nothing; the
/// diagnostics are found and the fixes computed only when one is chosen, within <see cref="Budget"/>.
/// </summary>
public static class CodeActionFixAll
{
    /// <summary>How long one fix-all may take before it is stopped. Settable so tests do not depend on a machine's speed.</summary>
    public static TimeSpan Budget { get; set; } = TimeSpan.FromSeconds(60);

    private static readonly (FixAllScope Scope, string Title)[] Scopes =
        [(FixAllScope.Document, "Fix all in document"), (FixAllScope.Project, "Fix all in project"), (FixAllScope.Solution, "Fix all in solution")];

    /// <summary>The fix-all entries for one offered fix, titled after it; none when its provider cannot fix all or the fix has no equivalence key.</summary>
    internal static IReadOnlyList<CodeActionCandidate> For(CodeActionCandidate fix, CodeFixProvider provider, Diagnostic diagnostic, Document document)
    {
        // Fix-all providers find "the same fix" for each other diagnostic by this key; without one there is nothing to match.
        if (fix.Action.EquivalenceKey is not { } key) return [];
        FixAllProvider? fixAll;
        ImmutableHashSet<FixAllScope> supported;
        try
        {
            fixAll = provider.GetFixAllProvider();
            if (fixAll is null) return [];
            supported = [.. fixAll.GetSupportedFixAllScopes()];
            if (!fixAll.GetSupportedFixAllDiagnosticIds(provider).Contains(diagnostic.Id)) return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
        return [.. Scopes.Where(scope => supported.Contains(scope.Scope))
            .Select(scope => fix with { Title = fix.Title + " › " + scope.Title, Action = new FixAllAction(fix.Title + " › " + scope.Title, scope.Scope, fixAll, provider, key, diagnostic.Id, document) })];
    }

    /// <summary>The scope of a fix-all entry, or null for any other action.</summary>
    public static FixAllScope? ScopeOf(CodeAction action) => action is FixAllAction fixAll ? fixAll.Scope : null;

    private sealed class FixAllAction(string title, FixAllScope scope, FixAllProvider fixAll, CodeFixProvider provider, string key, string id, Document document) : CodeAction
    {
        public override string Title => title;
        public override string? EquivalenceKey => null;
        public FixAllScope Scope => scope;

        protected override async Task<ImmutableArray<CodeActionOperation>> ComputeOperationsAsync(IProgress<CodeAnalysisProgress> progress, CancellationToken cancellationToken)
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(Budget);
            var token = budget.Token;
            var diagnostics = new Diagnostics(id);
            var context = scope == FixAllScope.Document
                ? new FixAllContext(document, provider, scope, key, [id], diagnostics, token)
                : new FixAllContext(document.Project, provider, scope, key, [id], diagnostics, token);
            try
            {
                var fix = await fixAll.GetFixAsync(context).ConfigureAwait(false);
                if (fix is null) return [];
                return await fix.GetOperationsAsync(document.Project.Solution, progress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException($"Fixing every {id} took longer than {Budget.TotalSeconds:0} seconds and was stopped. Fix a smaller scope, such as the document or the project.");
            }
        }
    }

    /// <summary>
    /// The diagnostics with one id, from the compiler and from the analyzers that report that id: the project's own and the IDE's.
    /// Analyzers that cannot report it are not run, which keeps a fix-all over a solution to the one rule.
    /// </summary>
    private sealed class Diagnostics(string id) : FixAllContext.DiagnosticProvider
    {
        private readonly bool _compiler = id.StartsWith("CS", StringComparison.Ordinal);

        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (model is null) return [];
            var found = new List<Diagnostic>();
            if (_compiler) found.AddRange(model.GetDiagnostics(cancellationToken: cancellationToken).Where(Matches));
            if (Analysis(document.Project, model.Compilation) is { } analysis)
            {
                found.AddRange((await analysis.GetAnalyzerSyntaxDiagnosticsAsync(model.SyntaxTree, cancellationToken).ConfigureAwait(false)).Where(Matches));
                found.AddRange((await analysis.GetAnalyzerSemanticDiagnosticsAsync(model, null, cancellationToken).ConfigureAwait(false)).Where(Matches));
            }
            return found.Where(diagnostic => diagnostic.Location.IsInSource && diagnostic.Location.SourceTree == model.SyntaxTree).Distinct();
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            (await GetAllDiagnosticsAsync(project, cancellationToken).ConfigureAwait(false)).Where(diagnostic => !diagnostic.Location.IsInSource);

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            if (compilation is null) return [];
            var found = new List<Diagnostic>();
            if (_compiler) found.AddRange(compilation.GetDiagnostics(cancellationToken).Where(Matches));
            if (Analysis(project, compilation) is { } analysis)
                found.AddRange((await analysis.GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false)).Where(Matches));
            return found.Distinct();
        }

        private bool Matches(Diagnostic diagnostic) => diagnostic.Id == id;

        private CompilationWithAnalyzers? Analysis(Project project, Compilation compilation)
        {
            var analyzers = project.AnalyzerReferences.SelectMany(reference => reference.GetAnalyzers(project.Language)).Concat(CodeActionCatalog.BuiltInAnalyzers)
                .Where(analyzer => Reports(analyzer, id)).ToImmutableArray();
            if (analyzers.IsEmpty) return null;
            return compilation.WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(project.AnalyzerOptions, null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false));
        }

        private static bool Reports(DiagnosticAnalyzer analyzer, string id)
        {
            try
            {
                return analyzer.SupportedDiagnostics.Any(descriptor => descriptor.Id == id);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return false;
            }
        }
    }
}
