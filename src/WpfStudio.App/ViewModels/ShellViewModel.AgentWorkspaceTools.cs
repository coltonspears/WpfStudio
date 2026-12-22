using System.Globalization;
using System.IO;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Core.Search;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the tools for quick actions, coverage, search, tasks, packages, Git and the API client reach it. Each member does what the
/// user's own command does, through the same panes, so that what an agent does shows up where the user looks: the change review, the
/// Tests pane's coverage, a task's terminal tab, the API client's history. Nothing here changes the Search pane or the Git repository.
/// Everything here runs on the UI thread.
/// </summary>
public sealed partial class ShellViewModel : IAgentWorkspaceShell
{
    /// <summary>The quick actions last listed for an agent, so that an id still means the same action after the editor's own Ctrl+. replaced the list.</summary>
    private sealed record AgentCodeActions(string Path, long Version, int Start, int Length, IReadOnlyList<CodeActionEntry> Actions);
    private AgentCodeActions? _agentCodeActions;
    // The repository git_status read last, which git_diff and git_log go on reading from.
    private string? _agentGitRoot;

    // ------------------------------------------------------------------ Quick actions

    async Task<StudioCodeActions> IAgentWorkspaceShell.CodeActionsForAgentAsync(CodeRange range, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        var (text, version, _) = await AgentBufferAsync(range.Path, synchronize: true, token);
        int start = OffsetForAgent(text, new(range.Path, range.Line, range.Column));
        int end = range.IsEmpty ? start : OffsetForAgent(text, new(range.Path, range.EndLine, range.EndColumn));
        var found = await _workspace.GetCodeActionsAsync(new(range.Path, start, end - start, version), token);
        _agentCodeActions = new(range.Path, found.Version, start, end - start, found.Actions);
        return new(found.Version, [.. found.Actions.Select(action => new StudioCodeAction(action.Id, action.Title, action.Kind))]);
    }

    /// <summary>
    /// Works out the action and shows its change in the IDE's review, as Ctrl+. does. Files the change touched that had no unsaved edits
    /// before are saved when the user lets agents save, so that the agent reads them from disk.
    /// </summary>
    async Task<CodeActionOutcome> IAgentWorkspaceShell.ApplyCodeActionForAgentAsync(string path, long version, string id, bool saveDocuments, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        long current = OpenEditor(path) is { IsCSharp: true } editor ? editor.State.Version : 0;
        if (current != version) throw new InvalidOperationException($"{Path.GetFileName(path)} changed since code_actions listed this action, so it may no longer fit. Call code_actions again.");
        // Applying a change, or listing another place, ends what the last list offered.
        if (_agentCodeActions is not { } listed || !IsPath(listed.Path, path) || listed.Version != version)
            throw new InvalidOperationException($"The actions code_actions listed for {Path.GetFileName(path)} are no longer on offer: another place was asked about, or an action was applied since. Call code_actions again.");
        var action = listed.Actions.FirstOrDefault(entry => entry.Id == id)
            ?? throw new InvalidOperationException("code_actions did not list this id the last time it was called for this file. Call code_actions again and pass one of its ids.");
        WorkspaceEditResult result;
        try
        {
            result = await _workspace.ApplyCodeActionAsync(new(path, version, action.Id), token);
        }
        catch (InvalidOperationException)
        {
            // The language service keeps only the latest list, which the editor's own Ctrl+. may have replaced: the same place is asked again.
            var again = await _workspace.GetCodeActionsAsync(new(path, listed.Start, listed.Length, version), token);
            var same = again.Actions.FirstOrDefault(entry => entry.Title == action.Title && entry.Kind == action.Kind)
                ?? throw new InvalidOperationException($"'{action.Title}' is no longer offered there. Call code_actions again.");
            result = await _workspace.ApplyCodeActionAsync(new(path, version, same.Id), token);
        }
        var targets = result.Documents.Where(document => document.Edits.Count > 0 || document.Create).ToArray();
        if (await ConfirmUnloadedProjectsAsync(action.Title, result) is not { } note) return new(action.Title, false, [], result.Warnings);
        if (note.Length > 0) result = result with { Warnings = [note, .. result.Warnings] };
        var before = targets.ToDictionary(document => document.Path, document => (Version: _store.Find(document.Path)?.Version, Dirty: _store.Find(document.Path)?.IsDirty ?? false), StringComparer.OrdinalIgnoreCase);
        Status = action.Title + "…";
        if (!await ReviewAndApplyAsync(action.Title, result))
        {
            EndProgressStatus(action.Title + "…");
            return new(action.Title, false, [], result.Warnings);
        }
        Status = "Applied: " + action.Title + (note.Length > 0 ? " · " + note : "");
        _agentCodeActions = null;
        var files = new List<CodeFileEdit>();
        foreach (var target in targets) files.Add(await KeepAgentEditAsync(target.Path, target.Edits.Count, target.Create, before[target.Path], saveDocuments));
        return new(action.Title, true, files, result.Warnings);
    }

    /// <summary>Saves a file a reviewed change touched, unless it had unsaved edits before; one left unsaved is shown in a tab.</summary>
    private async Task<CodeFileEdit> KeepAgentEditAsync(string path, int edits, bool created, (long? Version, bool Dirty) before, bool saveDocuments)
    {
        var document = _store.Find(path);
        bool changed = document is not null && (before.Version is null ? document.IsDirty : document.Version != before.Version);
        bool saved = false;
        string? error = null;
        if (changed && !before.Dirty && saveDocuments)
        {
            try
            {
                if (OpenEditor(path) is { } open) saved = await DocumentSessions.SaveDocumentAsync(open);
                else
                {
                    await _store.SaveAsync(document!, cancellationToken: CancellationToken.None);
                    _store.Close(document!);
                    saved = true;
                }
                if (!saved) error = NullIfEmpty(Status) ?? "The IDE did not save it.";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                error = ex.Message;
            }
        }
        if (changed && !saved && OpenEditor(path) is null && _store.Find(path) is { } kept) AddDocument(kept);
        return new(path, edits, created, saved, error);
    }

    // ------------------------------------------------------------------ Coverage

    StudioCoverage? IAgentWorkspaceShell.CoverageForAgent() => Coverage.ForAgent();

    Task<bool> IAgentWorkspaceShell.CoverageEditedForAgentAsync(string path, CancellationToken token) => Coverage.IsEditedForAgentAsync(path, token);

    async Task<StudioCoverageRun> IAgentWorkspaceShell.RunCoverageForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        if (IsBusy) throw new InvalidOperationException(BusyForAgent());
        // The run saves before it builds, as tests_run does: with saving not allowed there must be nothing left to save.
        DocumentSaving.Require(saveDocuments, "coverage_run", UnsavedForAgent());
        void Narrate(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Status) && ReferenceEquals(sender, this)) progress.Report(new(Status));
            else if (e.PropertyName == nameof(Tests.Status) && ReferenceEquals(sender, Tests) && Tests.IsRunning) progress.Report(new(Tests.Status));
        }
        PropertyChanged += Narrate;
        Tests.PropertyChanged += Narrate;
        StudioCoverageRun run;
        try
        {
            run = await Coverage.RunForAgentAsync(choices, token);
        }
        finally
        {
            PropertyChanged -= Narrate;
            Tests.PropertyChanged -= Narrate;
        }
        // The status bar says why nothing ran: the build failed, or the workspace was busy.
        return run.Ran ? run : run with { Status = "No test was run: " + Status };
    }

    // ------------------------------------------------------------------ Find in workspace

    /// <summary>Find in workspace over the whole workspace, with the Search pane's rules for which files count, and without touching the pane.</summary>
    async Task<StudioTextSearch> IAgentWorkspaceShell.SearchForAgentAsync(StudioTextQuery query, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        var pattern = SearchPattern(query.Query, query.MatchCase, query.WholeWord, query.Regex);
        GlobFilter filter;
        try
        {
            filter = GlobFilter.Parse(query.Include ?? "", query.Exclude ?? "");
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("A file pattern cannot be read: " + exception.Message, exception);
        }
        var root = WorkspaceRoot;
        var files = _allFiles.Where(path =>
        {
            var relative = root.Length > 0 && IsUnder(path, root) ? Path.GetRelativePath(root, path) : Path.GetFileName(path);
            if (IsBuildOutput(relative)) return false;
            if (query.Include is null && !SearchedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return false;
            return filter.Matches(relative);
        }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var buffers = _store.Documents.ToDictionary(document => document.Path, document => document.Content, StringComparer.OrdinalIgnoreCase);
        var found = new List<FileMatches>();
        var literal = query.Regex || !query.Query.All(char.IsAscii) ? null : query.Query;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        // Batches arrive on worker threads, in the order of the files' paths.
        var summary = await TextSearch.SearchAsync(files, buffers, pattern, SearchResultLimit, batch =>
        {
            lock (found) found.AddRange(batch);
        }, linked.Token, literal, query.MatchCase);
        FileMatches[] ordered;
        lock (found) ordered = [.. found.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
        var lines = ordered.SelectMany(file => file.Lines).Select(line => new StudioTextMatch(line.Path, line.Line, line.First.Start + 1, line.First.Length, line.Spans.Count, line.Text)).ToArray();
        var skipped = new List<string>();
        if (summary.SkippedLarge > 0) skipped.Add(Count(summary.SkippedLarge, "file", "files") + $" over {TextSearch.MaximumFileLength / (1024 * 1024)} MB");
        if (summary.SkippedBinary > 0) skipped.Add(Count(summary.SkippedBinary, "binary file", "binary files"));
        if (summary.Unreadable > 0) skipped.Add(Count(summary.Unreadable, "file", "files") + " that could not be read");
        return new(lines, summary.FilesSearched, summary.LimitReached, skipped.Count == 0 ? null : string.Join(", ", skipped));
    }

    // ------------------------------------------------------------------ Tasks

    Task<StudioTaskCatalog> IAgentWorkspaceShell.TasksForAgentAsync() => Tasks.CatalogForAgentAsync();
    Task<StudioTaskRun> IAgentWorkspaceShell.TaskForAgentAsync(string label, int tail) => Tasks.RunStateForAgentAsync(label, tail);
    Task<StudioTaskRun> IAgentWorkspaceShell.RunTaskForAgentAsync(string label, bool wait, int tail, CancellationToken token) => Tasks.RunForAgentAsync(label, wait, tail, token);
    bool IAgentWorkspaceShell.StopTaskForAgent(string label) => Tasks.StopForAgent(label);

    // ------------------------------------------------------------------ Packages

    Task<StudioPackages> IAgentWorkspaceShell.PackagesForAgentAsync(bool includeTransitive, CancellationToken token)
    {
        if (Workspace is not { } workspace) throw new InvalidOperationException(NoWorkspaceForAgent);
        return Features.Packages.PackagesForAgentAsync(workspace.Path, [.. workspace.Projects.Select(project => project.ProjectPath)], includeTransitive, token);
    }

    // ------------------------------------------------------------------ Git

    async Task<StudioGitStatus?> IAgentWorkspaceShell.GitStatusForAgentAsync(CancellationToken token)
    {
        if (Workspace is not { } workspace) throw new InvalidOperationException(NoWorkspaceForAgent);
        var snapshot = await Features.GitService.LoadAsync(workspace.Path, token, historyLimit: 1);
        _agentGitRoot = snapshot.Root;
        if (snapshot.Root is null)
            return snapshot.Message.Contains("not in a Git repository", StringComparison.OrdinalIgnoreCase) ? null : throw new InvalidOperationException(snapshot.Message);
        string? operation = snapshot.Operation switch
        {
            GitOperation.Merge => "merge", GitOperation.Rebase => "rebase", GitOperation.CherryPick => "cherry-pick", GitOperation.Revert => "revert", _ => null,
        };
        return new(snapshot.Root, snapshot.Branch, snapshot.Upstream, snapshot.Ahead, snapshot.Behind, operation is null ? null : operation + " in progress",
            [.. snapshot.Changes.Select(change => new StudioGitChange(change.Path, change.OriginalPath, change.IndexStatus, change.WorkTreeStatus))]);
    }

    async Task<StudioGitDiff> IAgentWorkspaceShell.GitDiffForAgentAsync(StudioGitChange change, bool staged, CancellationToken token)
    {
        var root = _agentGitRoot ?? throw new InvalidOperationException("Call git_status first.");
        var diff = await Features.GitService.GetDiffAsync(root, new GitChange(change.Path, change.OriginalPath, change.IndexStatus, change.WorkTreeStatus), staged, token);
        return new(change.Path, diff.Message is not null && diff.Text.Length == 0 ? null : diff.Text, diff.Message);
    }

    async Task<IReadOnlyList<StudioGitCommit>> IAgentWorkspaceShell.GitLogForAgentAsync(int skip, int count, CancellationToken token)
    {
        var root = _agentGitRoot ?? throw new InvalidOperationException("Call git_status first.");
        var commits = await Features.GitService.LoadHistoryAsync(root, skip, count, token);
        return [.. commits.Select(commit => new StudioGitCommit(commit.ShortId, commit.Author,
            DateTimeOffset.TryParse(commit.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : DateTimeOffset.MinValue,
            commit.Subject, NullIfEmpty(commit.Refs), commit.ParentCount))];
    }

    // ------------------------------------------------------------------ API client

    Task<StudioApiCatalog> IAgentWorkspaceShell.ApiRequestsForAgentAsync() => Features.ApiClient.CatalogForAgentAsync();

    Task<StudioApiResponse> IAgentWorkspaceShell.SendApiRequestForAgentAsync(string requestId, string? environment, Func<string, string?> refusal, CancellationToken token) =>
        Features.ApiClient.SendForAgentAsync(requestId, environment, refusal, token);
}
