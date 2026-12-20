using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;

namespace WpfStudio.Workspace;

// An edit can break files nobody has open: callers in the same project, and in every project that depends on it. The analysis of an
// open file compiles its own project once the edit settles, and those errors are kept here for the whole project. Projects without
// an open file are compiled here, after the edits have paused, when something they can see was declared differently.
public sealed partial class WorkspaceEngine
{
    private const int MaximumProjectErrors = 1000;
    // Later than the pass an open file's analysis starts, which this then waits for instead of compiling the same project twice.
    private static readonly TimeSpan ProjectErrorsDelay = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan LongestRest = TimeSpan.FromSeconds(10);

    /// <summary>What <see cref="GetProjectErrorsAsync"/> answers has changed.</summary>
    public event EventHandler? ProjectErrorsChanged;

    public Task<ProjectErrorsResult> GetProjectErrorsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            // Project files changed since this model was saved, so what it calls an error may only be missing from it. A refresh follows.
            if (_lifetime.IsModelOutOfDate) return Task.FromResult(new ProjectErrorsResult([], 0, 0));
            // A project that targets several frameworks is compiled once for each, and most errors are in all of them.
            var errors = _projectDiagnostics.Errors.Values.SelectMany(project => project).Distinct()
                .OrderBy(error => error.Path, StringComparer.OrdinalIgnoreCase).ThenBy(error => error.Start).ToArray();
            return Task.FromResult(new ProjectErrorsResult(errors.Take(MaximumProjectErrors).ToArray(), errors.Length, _projectDiagnostics.Due.Count));
        }
    }

    /// <summary>
    /// Text in these projects changed. Their results no longer stand, nor, when <paramref name="declarations"/> changed, do those of
    /// the projects that depend on them. A check of any other project goes on: what it is compiling still is what that project says.
    /// </summary>
    private void ProjectsChanged(Solution solution, IEnumerable<ProjectId> projects, bool declarations)
    {
        AssertGateHeld();
        var affected = projects.ToHashSet();
        if (affected.Count == 0) return;
        if (declarations)
        {
            var graph = solution.GetProjectDependencyGraph();
            foreach (var project in affected.ToArray()) affected.UnionWith(graph.GetProjectsThatTransitivelyDependOnThisProject(project));
        }
        _projectDiagnostics.MarkDue(affected);
        CheckDueProjects();
    }

    /// <summary>
    /// The solution in which this text changes declarations that only their own class can use, so that no other project needs checking
    /// for it. Null when the text changes something another project may see, or nothing at all.
    /// </summary>
    private async Task<Solution?> SolutionWithPrivateChangesAsync(string path, UpdateDocumentRequest request, CancellationToken cancellationToken)
    {
        Solution? authored;
        lock (_gate)
        {
            if (_documents.OpenVersion(path) == request.Version) return null;
            authored = _pages.Authored;
        }
        var ids = authored?.GetDocumentIdsWithFilePath(path) ?? [];
        if (ids.IsEmpty) return null;
        var text = SourceText.From(request.Text);
        foreach (var id in ids)
        {
            if (authored!.GetDocument(id) is not { } document || await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false) is not { } before) return null;
            if (DeclarationVisibility.IsSeenByOtherProjects(await before.GetRootAsync(cancellationToken).ConfigureAwait(false),
                await before.WithChangedText(text).GetRootAsync(cancellationToken).ConfigureAwait(false))) return null;
        }
        return authored;
    }

    /// <summary>
    /// Marks the projects whose pages now declare something else to C#, such as a renamed field. A page that cannot be read while it
    /// is being typed declares less for that moment only, so it counts again when it is complete.
    /// </summary>
    private void PagesPublished(XamlPageSemanticProjectionResult result)
    {
        AssertGateHeld();
        var known = _projectDiagnostics.PageDeclarations;
        bool first = known is null;
        known ??= _projectDiagnostics.PageDeclarations = [];
        var changed = new HashSet<ProjectId>();
        foreach (var page in result.Pages.Where(page => page.IsComplete))
        {
            var declared = page.ProjectionDocumentId is { } id && result.Solution.GetDocument(id)?.TryGetText(out var text) == true
                ? Convert.ToHexString(text.GetContentHash().AsSpan()) : "";
            var key = (page.Input.ProjectId, page.Input.Path);
            if (known.TryGetValue(key, out var before) && before == declared) continue;
            known[key] = declared;
            changed.Add(page.Input.ProjectId);
        }
        if (!first) ProjectsChanged(result.Solution, changed, declarations: true);
    }

    private void CheckDueProjects()
    {
        AssertGateHeld();
        // A load ends by coming here itself.
        if (_projectDiagnostics.IsChecking || _projectDiagnostics.Due.Count == 0 || _lifetime.IsLoading) return;
        _projectDiagnostics.IsChecking = true;
        var token = _projectDiagnostics.Checks.Token;
        Task.Run(() => CheckDueProjectsAsync(token), CancellationToken.None).Forget(exception => Console.Error.WriteLine("Project errors: " + exception.Message));
    }

    private async Task CheckDueProjectsAsync(CancellationToken token)
    {
        try
        {
            while (await NextDueProjectAsync(token).ConfigureAwait(false) is { } project)
            {
                try
                {
                    await CheckProjectAsync(project, token).ConfigureAwait(false);
                }
                // The project changed again meanwhile, and is still due.
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            }
            // The last project's result was announced while it still counted as under way.
            ProjectErrorsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_gate)
                if (!token.IsCancellationRequested)
                {
                    _projectDiagnostics.IsChecking = false;
                    CheckDueProjects();
                }
        }
    }

    /// <summary>
    /// The project to check next, once nothing has been edited for a while; null when none is due. One that had errors goes first,
    /// because it is the one being fixed.
    /// </summary>
    private async Task<ProjectId?> NextDueProjectAsync(CancellationToken token)
    {
        while (true)
        {
            TimeSpan remaining;
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                if (_projectDiagnostics.Due.Count == 0)
                {
                    _projectDiagnostics.RoundEnded();
                    return null;
                }
                remaining = _projectDiagnostics.Wait(ProjectErrorsDelay, LongestRest);
                if (remaining <= TimeSpan.Zero && _projectDiagnostics.Urgent > 0) remaining = TimeSpan.FromMilliseconds(50);
            }
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, token).ConfigureAwait(false);
                continue;
            }
            await EnsurePageProjectionAsync(token).ConfigureAwait(false);
            bool several;
            ProjectId? next;
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                if (_pages.Pending || CurrentSolution is not { } solution)
                {
                    if (CurrentSolution is null) return null;
                    continue;
                }
                var due = _projectDiagnostics.Due;
                foreach (var gone in due.Keys.Where(id => !solution.ContainsProject(id)).ToArray()) due.Remove(gone);
                next = solution.GetProjectDependencyGraph().GetTopologicallySortedProjects(token).Where(due.ContainsKey)
                    .OrderBy(id => _projectDiagnostics.Errors.TryGetValue(id, out var errors) && errors.Length > 0 ? 0 : 1).FirstOrDefault();
                if (next is null) continue;
                _projectDiagnostics.RoundStarted();
                several = due.Count > 1;
            }
            if (several) ProjectErrorsChanged?.Invoke(this, EventArgs.Empty);
            return next;
        }
    }

    /// <summary>Answers a request somebody waits for without starting on another project meanwhile. Compiling one uses every processor.</summary>
    private async Task<T> AheadOfChecksAsync<T>(Func<Task<T>> request)
    {
        lock (_gate) _projectDiagnostics.Urgent++;
        try
        {
            return await request().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _projectDiagnostics.Urgent--;
        }
    }

    private async Task CheckProjectAsync(ProjectId id, CancellationToken token)
    {
        Project project;
        long mark;
        lock (_gate)
        {
            if (CurrentSolution?.GetProject(id) is not { } current || !_projectDiagnostics.Due.TryGetValue(id, out mark)) return;
            project = current;
        }
        try
        {
            await CheckProjectAsync(project, mark, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Console.Error.WriteLine("Project errors: " + exception.Message);
            // Trying the same again would fail the same way. An edit that came meanwhile is something else, and stays due.
            lock (_gate) if (!token.IsCancellationRequested && _projectDiagnostics.Due.TryGetValue(id, out var latest) && latest == mark) _projectDiagnostics.Due.Remove(id);
        }
    }

    private async Task CheckProjectAsync(Project project, long mark, CancellationToken token)
    {
        var id = project.Id;
        var compilation = await project.GetCompilationAsync(token).ConfigureAwait(false);
        Task finished;
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (!_projectDiagnostics.Due.TryGetValue(id, out var latest) || latest != mark) return;
            if (compilation is null)
            {
                _projectDiagnostics.Due.Remove(id);
                return;
            }
            // An open file's analysis may have started on this project already. It is marked again whenever that becomes outdated.
            if (!_projectDiagnostics.Passes.TryGetValue(id, out var pass) || pass.Diagnostics is not null || pass.Cancellation.IsCancellationRequested)
            {
                _projectDiagnostics.Passes[id] = pass = new(compilation);
                pass.Completion = RunProjectDiagnosticsAsync(project, pass, TimeSpan.Zero);
            }
            finished = pass.Completion;
        }
        await finished.ConfigureAwait(false);
    }

    /// <summary>Keeps what a finished pass found for the whole project, and says whether that differs from what was known.</summary>
    private bool RecordProjectErrors(Project project, ImmutableArray<Diagnostic> diagnostics)
    {
        AssertGateHeld();
        _projectDiagnostics.Due.Remove(project.Id);
        var errors = ProjectErrors(project, diagnostics);
        bool changed = !(_projectDiagnostics.Errors.GetValueOrDefault(project.Id) ?? []).SequenceEqual(errors);
        _projectDiagnostics.Errors[project.Id] = errors;
        return changed;
    }

    private WorkspaceDiagnostic[] ProjectErrors(Project project, ImmutableArray<Diagnostic> diagnostics)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        // Code-behind cannot be judged while its page does not say which fields it has. It is checked again when the page does.
        var unreadable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in _pages.Result?.Pages.Where(page => page.Input.ProjectId == project.Id && !page.IsComplete) ?? [])
        {
            unreadable.Add(page.Input.Path + ".cs");
            _projectDiagnostics.PageDeclarations?.Remove((page.Input.ProjectId, page.Input.Path));
        }
        if (errors.Length == 0) return [];
        // Without even System.Object the project was loaded without its references, and every other error only repeats that.
        if (errors.FirstOrDefault(diagnostic => diagnostic.Id == "CS0518") is { } unreferenced) errors = [unreferenced];
        // Not what a source generator or the page projection wrote: neither is a file that can be opened and corrected.
        var authored = project.Documents.Select(document => document.FilePath).OfType<string>()
            .Where(path => !IsGenerated(path) && !unreadable.Contains(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = project.FilePath is { } file ? Path.GetFileNameWithoutExtension(file) : project.Name;
        return errors.Where(diagnostic => !diagnostic.Location.IsInSource || authored.Contains(diagnostic.Location.SourceTree!.FilePath))
            .Select(diagnostic => ToDiagnostic(diagnostic) with { ProjectPath = project.FilePath, ProjectName = name })
            .Distinct().Take(MaximumProjectErrors).ToArray();
    }
}
