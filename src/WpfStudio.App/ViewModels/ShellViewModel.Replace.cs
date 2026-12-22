using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Search;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Replace in files, over the matches the Search pane shows. Nothing is written blind: the changes are worked out from each
/// file's current text, shown in the change review, and applied through the same checks renames go through. Open editors
/// change in place, with undo; files that are not open are written to disk in their own encoding and line endings. A file
/// that changed since the search, a generated file and a read-only file are left alone, and the review says so.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The Replace row under the query.</summary>
    [ObservableProperty]
    public partial bool IsReplaceShown { get; set; }

    [ObservableProperty]
    public partial string ReplaceText { get; set; } = "";

    /// <summary>Gives each replacement the case of the text it replaces: FOO, foo or Foo.</summary>
    [ObservableProperty]
    public partial bool ReplacePreserveCase { get; set; }

    [ObservableProperty]
    public partial bool IsReplaceFocusRequested { get; set; }

    partial void ReplaceAvailabilityChanged()
    {
        ReplaceAllCommand.NotifyCanExecuteChanged();
        ReplaceLineCommand.NotifyCanExecuteChanged();
        ReplaceInFileCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsSearchingChanged(bool value) => ReplaceAvailabilityChanged();

    /// <summary>Ctrl+Shift+H: the Search pane with its Replace row, the query box focused and filled from the editor's selection.</summary>
    [RelayCommand]
    private void ReplaceInFiles()
    {
        if (ActiveDocument?.SelectedText is { Length: > 0 and < 200 } selected && !selected.Contains('\n')) SearchQuery = selected;
        IsReplaceShown = true;
        ToolRequested?.Invoke(Workbenches.Search);
        if (SearchQuery.Length > 0) IsReplaceFocusRequested = true; else IsSearchFocusRequested = true;
    }

    private bool CanReplace() => _textSearch is not null && !IsSearching && SearchResults.Count > 0;
    private bool CanReplaceRow(NavigationResult? row) => row is not null && CanReplace() && _textSearch!.Files.ContainsKey(row.Path);

    /// <summary>Replaces every match the list shows, after the review.</summary>
    [RelayCommand(CanExecute = nameof(CanReplace))]
    private Task ReplaceAllAsync() => GuardAsync(() => ReplaceAsync(_ => true, "all files"));

    /// <summary>Replaces the matches on one row's line.</summary>
    [RelayCommand(CanExecute = nameof(CanReplaceRow))]
    private Task ReplaceLineAsync(NavigationResult? row) => row is null ? Task.CompletedTask
        : GuardAsync(() => ReplaceAsync(line => line.Path.Equals(row.Path, StringComparison.OrdinalIgnoreCase) && line.Line == row.Line, $"line {row.Line} of {row.FileName}"));

    /// <summary>Replaces the matches in the file of a row.</summary>
    [RelayCommand(CanExecute = nameof(CanReplaceRow))]
    private Task ReplaceInFileAsync(NavigationResult? row) => row is null ? Task.CompletedTask
        : GuardAsync(() => ReplaceAsync(line => line.Path.Equals(row.Path, StringComparison.OrdinalIgnoreCase), row.FileName));

    /// <summary>
    /// Replaces the matches of the shown search on the lines <paramref name="take"/> picks, and only those the list still
    /// shows. Builds every file's change first, reviews them together, then applies them as one edit.
    /// </summary>
    private async Task ReplaceAsync(Func<LineMatch, bool> take, string where)
    {
        if (_textSearch is not { } run || IsSearching)
        {
            Status = "Search first: Replace works on the matches the Search pane shows";
            return;
        }
        var shown = SearchResults.Select(row => (row.Path, row.Line)).ToHashSet();
        var targets = run.Files.Values
            .Select(file => file with { Lines = file.Lines.Where(line => take(line) && shown.Contains((line.Path, line.Line))).ToArray() })
            .Where(file => file.Lines.Count > 0).OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (targets.Length == 0)
        {
            Status = "No match to replace";
            return;
        }
        var request = new ReplaceRequest(run.Pattern, ReplaceText, run.UseRegex, ReplacePreserveCase);
        var workspace = Workspace;
        var root = WorkspaceRoot;
        var notes = new List<string>();
        var protectedFiles = targets.Where(file => IsProtectedFromReplace(file.Path, root)).ToArray();
        if (protectedFiles.Length > 0)
            notes.Add($"Not changed, generated or read-only: {string.Join(", ", protectedFiles.Select(file => Path.GetFileName(file.Path)).Take(8))}{(protectedFiles.Length > 8 ? $" and {protectedFiles.Length - 8} more" : "")}.");
        var writable = targets.Except(protectedFiles).ToArray();
        if (writable.Length == 0)
        {
            Status = "The matches are only in generated or read-only files, which Replace does not change";
            return;
        }

        var changes = new List<FileChange>();
        var documents = new List<DocumentState>();
        var guards = new List<Func<bool>>();
        var changedSince = new List<string>();
        var unreadable = new List<string>();
        var unsavedElsewhere = new List<string>();
        int count = 0;
        // Preparing opens closed files to read them; those nobody keeps are closed again on the way out, whatever happens.
        await _verifiedEdits.ReleasingOpenedTargetsAsync(writable.Select(file => file.Path), async () =>
        {
            foreach (var file in writable)
            {
                DocumentState document;
                try
                {
                    document = await _store.OpenAsync(file.Path, _lifetime.Token);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    unreadable.Add(Path.GetFileName(file.Path));
                    continue;
                }
                // A buffer with unsaved edits and no tab (another edit can leave one) would be saved with edits nobody saw:
                // show it instead, and leave it alone.
                if (document.IsDirty && !Documents.Any(editor => ReferenceEquals(editor.State, document)))
                {
                    unsavedElsewhere.Add(Path.GetFileName(file.Path));
                    AddDocument(document);
                    continue;
                }
                if (TextReplace.Replace(file, document.Content, request) is not { } replacement)
                {
                    changedSince.Add(Path.GetFileName(file.Path));
                    continue;
                }
                if (replacement.Count == 0 || replacement.Before == replacement.After) continue;
                count += replacement.Count;
                changes.Add(new FileChange(document.Path, replacement.Before, replacement.After, Count(replacement.Count, "replacement", "replacements")));
                documents.Add(document);
                guards.Add(_verifiedEdits.Remember(document));
            }
            if (changedSince.Count > 0) notes.Add($"Changed since the search, so not changed: {string.Join(", ", changedSince.Take(8))}{(changedSince.Count > 8 ? $" and {changedSince.Count - 8} more" : "")}. Search again to include them.");
            if (unreadable.Count > 0) notes.Add($"Could not be read: {string.Join(", ", unreadable.Take(8))}.");
            if (unsavedElsewhere.Count > 0) notes.Add($"Had unsaved edits that were not in a tab, so not changed and opened instead: {string.Join(", ", unsavedElsewhere.Take(8))}.");
            if (TextReplace.SavedAtOnceNote(documents.Count(document => !Documents.Any(editor => ReferenceEquals(editor.State, document)))) is { } saved) notes.Add(saved);
            if (changes.Count == 0)
            {
                Status = "Nothing to replace. " + string.Join(" ", notes);
                return;
            }

            bool Current() => !_disposed && ReferenceEquals(workspace, Workspace) && guards.All(unchanged => unchanged());
            var title = $"{TextReplace.Describe(run.Query, ReplaceText)}: {Count(count, "replacement", "replacements")} in {Count(changes.Count, "file", "files")}";
            switch (await _verifiedEdits.ReviewAsync(title, changes, string.Join(Environment.NewLine, notes), Current))
            {
                case VerifiedEditReview.Unchanged:
                    Status = "Nothing to replace";
                    return;
                case VerifiedEditReview.Declined:
                    Status = "Replace cancelled";
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    throw new InvalidOperationException("Files changed while the replace was being reviewed. Search again, then replace.");
            }
            // Its own transaction: files written to disk below are closed again, so "Undo last workspace edit" could not
            // restore them, and must not be blocked by them either. Open editors keep their own undo.
            var open = documents.Where(document => Documents.Any(editor => ReferenceEquals(editor.State, document))).ToHashSet();
            await new WorkspaceEditTransaction(_store).ApplyAsync(changes, _lifetime.Token, Current);
            var written = 0;
            var failed = new List<string>();
            foreach (var document in documents.Where(document => !open.Contains(document)))
            {
                try
                {
                    await _store.SaveAsync(document, cancellationToken: _lifetime.Token);
                    Messenger.Send(new DocumentSavedMessage(document));
                    written++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The new text stays in a tab, unsaved, rather than being lost with the closed buffer.
                    failed.Add(document.Name + ": " + exception.Message);
                    AddDocument(document);
                }
            }
            if (written > 0) XamlAnalysis.RequestKeepingResults();
            ForgetReplacedLines(changes, writable);
            Status = $"Replaced {Count(count, "match", "matches")} in {where}: {Count(changes.Count, "file", "files")}"
                + (open.Count > 0 ? $", {Count(open.Count, "open file", "open files")} changed in the editor (save to keep)" : "")
                + (changedSince.Count > 0 ? $"; {Count(changedSince.Count, "file", "files")} changed since the search left alone" : "")
                + (failed.Count > 0 ? $"; {failed.Count} could not be written and are open unsaved" : "");
            foreach (var failure in failed) AppendOutput("Replace in files: " + failure);
        });
    }

    /// <summary>
    /// After a replace, the list shows what is left: each changed file is matched again in its new text, and the lines that
    /// were replaced are dropped, so other lines of that file stay listed with their places up to date.
    /// </summary>
    private void ForgetReplacedLines(IReadOnlyList<FileChange> changes, IReadOnlyList<FileMatches> replaced)
    {
        if (_textSearch is not { } run) return;
        foreach (var change in changes)
        {
            // A replacement that adds or removes lines moves the ones below it; then nothing of the file is kept.
            bool linesKept = change.Before.AsSpan().Count('\n') == change.After.AsSpan().Count('\n');
            var done = replaced.Where(file => file.Path.Equals(change.Path, StringComparison.OrdinalIgnoreCase)).SelectMany(file => file.Lines).Select(line => line.Line).ToHashSet();
            var left = linesKept ? TextSearch.FindIn(change.Path, change.After, run.Pattern, SearchResultLimit).Where(line => !done.Contains(line.Line)).ToArray() : [];
            if (left.Length == 0) run.Files.Remove(change.Path);
            else run.Files[change.Path] = new FileMatches(change.Path, TextSearch.HashOf(change.After), left);
        }
        var rows = run.Files.Values.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .SelectMany(file =>
            {
                var folder = RelativeDirectory(file.Path);
                return file.Lines.Select(line => RowFor(line) with { Folder = folder });
            }).ToArray();
        SearchResults.ReplaceAll(rows);
        int matches = run.Files.Values.Sum(file => file.MatchCount);
        SearchResultsTitle = rows.Length == 0 ? $"No match of “{run.Query}” left in the files searched"
            : $"{Count(matches, "match", "matches")} of “{run.Query}” left in {Count(run.Files.Count, "file", "files")}";
        ReplaceAvailabilityChanged();
    }

    /// <summary>Generated sources, build output, files under the generated-sources cache and read-only files are not replaced in.</summary>
    private bool IsProtectedFromReplace(string path, string root)
    {
        var relative = root.Length > 0 && IsUnder(path, root) ? Path.GetRelativePath(root, path) : Path.GetFileName(path);
        if (TextReplace.IsGenerated(relative)) return true;
        try
        {
            EnsureCodeActionTargetEditable(path);
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
