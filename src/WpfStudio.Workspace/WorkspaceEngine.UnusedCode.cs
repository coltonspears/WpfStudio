using System.Diagnostics;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private sealed record UnusedCodeRun(string Id, Solution Solution, IReadOnlyList<UnusedCodeXamlFile> Xaml, IReadOnlyList<string> Limits, UnusedCodeFinder.UnusedCodeSession? Session);
    private (string Id, Task<UnusedCodeRun> Run)? _unusedCodeRun;
    private int _unusedCodeFinished;

    /// <summary>
    /// Find unused code for one project (or the solution). The shell asks project by project to show progress; the requests of one run
    /// share its first request's snapshot of the solution and its XAML, read once, so every project is judged against the same code
    /// and the XAML is analysed once per run rather than once per project. Nothing is kept after the next run starts.
    /// </summary>
    public async Task<UnusedCodeReport> FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await FindUnusedCodeInRunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The snapshot holds a whole solution's compilations: it is let go as soon as the run's last request is over.
            lock (_gate)
                if (_unusedCodeRun?.Id == request.RunId && ++_unusedCodeFinished >= request.RunSize) _unusedCodeRun = null;
        }
    }

    private async Task<UnusedCodeReport> FindUnusedCodeInRunAsync(UnusedCodeRequest request, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var run = await UnusedCodeRunAsync(request, cancellationToken).ConfigureAwait(false);
        var solution = run.Solution;
        string? scope = request.ProjectPath is null ? null : Path.GetFullPath(request.ProjectPath);
        var projects = solution.Projects.Where(project => project.Language == LanguageNames.CSharp
            && (scope is null || project.FilePath is { } path && Path.GetFullPath(path).Equals(scope, StringComparison.OrdinalIgnoreCase))).Select(project => project.Id).ToArray();
        if (projects.Length == 0)
            return new(false, [], 0, 0, clock.ElapsedMilliseconds, [], Status: scope is null ? "The loaded solution has no C# project." : "The project is not part of the loaded solution. Reload the workspace and try again.");
        // A run of several requests shares one session, so each project's code is read once however many projects it could use.
        var analysis = run.Session is { } session && request.FilePath is null
            ? await session.FindAsync(projects, cancellationToken).ConfigureAwait(false)
            : await UnusedCodeFinder.FindAsync(new(solution, projects, request.FilePath, request.Settings, run.Xaml, run.Limits, Math.Max(1, request.MaximumFindings)),
                cancellationToken).ConfigureAwait(false);
        int distinct = projects.Select(id => solution.GetProject(id)!.FilePath ?? id.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new(true, analysis.Findings, analysis.Candidates, distinct, clock.ElapsedMilliseconds, analysis.Limits, analysis.Truncated);
    }

    /// <summary>The removal of what Find unused code reported, as edits for the change review. Nothing is written here.</summary>
    public async Task<WorkspaceEditResult> RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution solution;
        Dictionary<string, long> versions;
        lock (_gate)
        {
            solution = RequireSolution();
            versions = _documents.Versions();
        }
        var plan = await UnusedCodeRemoval.PlanAsync(solution, request.Targets, cancellationToken).ConfigureAwait(false);
        var documents = new List<DocumentEdits>();
        foreach (var (path, (document, text, changes)) in plan.Files)
        {
            if (IsGenerated(path)) throw new InvalidOperationException($"{Path.GetFileName(path)} is generated, so nothing is removed from it.");
            documents.Add(new(document.FilePath!, versions.GetValueOrDefault(path), changes.Select(ToEdit).ToArray(), TextHash(text.ToString())));
        }
        return new(documents, plan.Warnings, ApiChanges: await PublicSurface.ChangedAsync(solution, Apply(solution, plan), cancellationToken).ConfigureAwait(false));

        static Solution Apply(Solution solution, UnusedCodeRemovalPlan plan)
        {
            foreach (var (_, (document, text, changes)) in plan.Files)
                foreach (var id in solution.GetDocumentIdsWithFilePath(document.FilePath!)) solution = solution.WithDocumentText(id, text.WithChanges(changes));
            return solution;
        }
    }

    private Task<UnusedCodeRun> UnusedCodeRunAsync(UnusedCodeRequest request, CancellationToken token)
    {
        lock (_gate)
        {
            if (_unusedCodeRun is { } known && known.Id == request.RunId && !known.Run.IsFaulted && !known.Run.IsCanceled) return known.Run.WaitAsync(token);
            var run = CaptureUnusedCodeRunAsync(request, token);
            if (_unusedCodeRun?.Id != request.RunId) _unusedCodeFinished = 0;
            _unusedCodeRun = (request.RunId, run);
            return run;
        }
    }

    private async Task<UnusedCodeRun> CaptureUnusedCodeRunAsync(UnusedCodeRequest request, CancellationToken token)
    {
        await Task.Yield();
        await EnsurePageProjectionAsync(token).ConfigureAwait(false);
        string origin;
        lock (_gate)
        {
            var solution = RequireSolution();
            origin = solution.FilePath ?? solution.Projects.Select(project => project.FilePath).FirstOrDefault(path => path is not null)
                ?? throw new InvalidOperationException("The loaded solution has no project file.");
        }
        // The XAML scan is the same one Find references, rename and CodeLens use: every evaluated XAML file with the binding and event
        // uses the XAML language service ties to declarations. Typing while it runs makes it start again; three tries, then the error.
        SymbolSnapshot? snapshot = null;
        for (int attempt = 0; snapshot is null; attempt++)
        {
            try
            {
                snapshot = await CaptureSymbolSnapshotAsync(new SymbolReferenceRequest(origin, 0, 0, null, null, request.XamlOverlays), acceptRecentVerification: true, token).ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (attempt < 2 && !token.IsCancellationRequested)
            {
                await EnsurePageProjectionAsync(token).ConfigureAwait(false);
            }
        }
        var xaml = snapshot.Files.Select(file => new UnusedCodeXamlFile(file.Project.Id, file.Path, file.Text, file.Occurrences)).ToList();
        // The scan can stop short of a large solution's XAML, and leaves out files it could not tie to a project. Their words are searched
        // all the same, so a name in any XAML file under a project's folder keeps its declaration from being called certainly unused.
        xaml.AddRange(await Task.Run(() => UnusedXamlOnDisk(snapshot.Solution, xaml.Select(file => file.Path), token), token).ConfigureAwait(false));
        IReadOnlyList<string> limits = snapshot.Complete ? [] : BoundedWarnings(snapshot.Warnings).Take(8).ToArray();
        var session = request.RunSize <= 1 ? null : new UnusedCodeFinder.UnusedCodeSession(new(snapshot.Solution,
            [.. snapshot.Solution.Projects.Where(project => project.Language == LanguageNames.CSharp).Select(project => project.Id)], null, request.Settings, xaml, limits,
            Math.Max(1, request.MaximumFindings)));
        return new(request.RunId, snapshot.Solution, xaml, limits, session);
    }

    /// <summary>XAML files in the projects' folders that the symbol scan did not return, with their text (null when unreadable).</summary>
    private static List<UnusedCodeXamlFile> UnusedXamlOnDisk(Solution solution, IEnumerable<string> known, CancellationToken token)
    {
        var seen = new HashSet<string>(known.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<UnusedCodeXamlFile>();
        foreach (var project in solution.Projects.Where(project => project.Language == LanguageNames.CSharp))
        {
            if (Path.GetDirectoryName(project.FilePath) is not { } folder || !folders.Add(folder)) continue;
            var pending = new Stack<string>([folder]);
            while (pending.TryPop(out var directory))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    foreach (var child in Directory.EnumerateDirectories(directory))
                        if (Path.GetFileName(child) is var name && !name.StartsWith('.') && !name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                            && !name.Equals("obj", StringComparison.OrdinalIgnoreCase) && !name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                            && !File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) pending.Push(child);
                    foreach (var path in Directory.EnumerateFiles(directory, "*.xaml"))
                    {
                        if (!seen.Add(Path.GetFullPath(path))) continue;
                        string? text;
                        try
                        {
                            text = File.ReadAllText(path);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            text = null;
                        }
                        found.Add(new(project.Id, path, text, []));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
        return found;
    }
}
