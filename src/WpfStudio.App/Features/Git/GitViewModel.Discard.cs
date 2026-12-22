using System.Collections;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// Discarding whole files and staging, unstaging or discarding part of a file. Every discard says what is lost and asks first;
/// files Git cannot restore go to the Recycle Bin, and the shell's before-discard hook sees every file before it changes.
/// </summary>
public sealed partial class GitViewModel
{
    /// <summary>The working changes selected in the list (several with Ctrl or Shift), set by the pane.</summary>
    public IList? SelectedWorkingChanges { get; set; }
    /// <summary>The staged changes selected in the list, set by the pane.</summary>
    public IList? SelectedStagedChanges { get; set; }

    /// <summary>The changed lines of the diff's current change (navigated to or clicked in), from the diff view.</summary>
    [ObservableProperty]
    public partial PatchSelection? CurrentChangeLines { get; set; }

    /// <summary>The changed lines inside the diff's text selection, from the diff view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffSelection))]
    public partial PatchSelection? DiffSelection { get; set; }

    public bool HasDiffSelection => DiffSelection is not null;

    partial void OnCurrentChangeLinesChanged(PatchSelection? value) => NotifyDiscardCommands();
    partial void OnDiffSelectionChanged(PatchSelection? value) => NotifyDiscardCommands();
    partial void OnCurrentDiffChanged(GitDiff? value) => NotifyDiscardCommands();

    private void NotifyDiscardCommands()
    {
        foreach (var command in new IRelayCommand[] { DiscardFileCommand, DiscardStagedFileCommand, DiscardAllCommand, StageCurrentChangeCommand, DiscardCurrentChangeCommand,
            UnstageCurrentChangeCommand, StageSelectedLinesCommand, DiscardSelectedLinesCommand, UnstageSelectedLinesCommand })
            command.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ Whole files

    private bool CanDiscardAll() => CanOperate() && (Staged.Count > 0 || Unstaged.Count > 0);

    /// <summary>Discards a file's working changes (its staged version stays), or those of every selected working file when it is one of them.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUseChange))]
    private Task DiscardFileAsync(GitChange? change, CancellationToken cancel) => change is null ? Task.CompletedTask :
        DiscardAsync([.. Chosen(change, SelectedWorkingChanges).Select(item => (item, false))], cancel);

    /// <summary>Discards a staged file completely, back to its last commit, or every selected staged file when it is one of them.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUseChange))]
    private Task DiscardStagedFileAsync(GitChange? change, CancellationToken cancel) => change is null ? Task.CompletedTask :
        DiscardAsync([.. Chosen(change, SelectedStagedChanges).Select(item => (item, true))], cancel);

    /// <summary>Discards every change, staged or not, and moves untracked files to the Recycle Bin.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDiscardAll))]
    private Task DiscardAllAsync(CancellationToken cancel) =>
        DiscardAsync([.. Staged.Concat(Unstaged).Select(change => (change, true))], cancel, all: true);

    private static IEnumerable<GitChange> Chosen(GitChange change, IList? selected)
    {
        var many = selected?.OfType<GitChange>().ToList();
        return many is { Count: > 1 } && many.Contains(change) ? many : [change];
    }

    /// <param name="all">Discard every change, including files that only changed when open documents were saved.</param>
    private Task DiscardAsync(IReadOnlyList<(GitChange Change, bool IncludeStaged)> items, CancellationToken cancel, bool all = false)
    {
        var label = all ? "Discard all changes" : items.Count == 1 ? "Discard " + items[0].Change.Path : $"Discard {items.Count} files";
        return MutateAsync(label, async token =>
        {
            var root = RepositoryRoot!;
            // Saved first, so what the question names and counts is what is on disk, unsaved edits included.
            if (!await ((IGitOperationHost)this).SaveOpenDocumentsAsync(token)) throw new InvalidOperationException("Nothing was discarded because open documents could not be saved.");
            var current = (await _service.LoadAsync(root, token, historyLimit: 1)).Changes;
            // Every entry at a chosen path is taken, so a file re-created over a staged deletion ("D" and "??") is recycled, not overwritten.
            var chosen = items.GroupBy(item => item.Change.Path, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Any(item => item.IncludeStaged), StringComparer.Ordinal);
            var fresh = all
                ? current.Select(change => (change, true)).ToList()
                : current.Where(change => chosen.ContainsKey(change.Path)).Select(change => (change, chosen[change.Path])).ToList();
            var hasHead = await _service.HasCommitsAsync(root, token);
            var plan = GitDiscardPlan.Create(fresh, hasHead);
            if (plan.IsEmpty)
                throw new InvalidOperationException(plan.Refused.Count > 0 ? "Conflicted files are not discarded. Resolve them, or abort the merge." : "There is nothing to discard.");
            var summary = await _service.DescribeDiscardAsync(root, plan, hasHead, RecycleBin.Name, token);
            var names = ListOf(plan.Paths);
            if (!await ConfirmAsync("Discard changes?", $"Discard {summary}\n\n{names}\n\nOpen documents were saved first, so their edits to these files are discarded too. This cannot be undone from WpfStudio."))
                throw new OperationCanceledException();
            await BeforeDiscardAsync(plan.Paths, token);
            var recycled = new List<string>();
            foreach (var path in plan.Recycle)
            {
                var full = Path.GetFullPath(Path.Combine(root, path));
                if (!File.Exists(full) && !Directory.Exists(full)) continue;
                // Keeps the file when it cannot be recycled, and stops: the files after it and every Git step are left alone.
                try
                {
                    RecycleBin.Recycle(full);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    var stopped = new InvalidOperationException(await StoppedPartWayAsync(root, plan, recycled, path, exception), exception);
                    throw recycled.Count > 0 ? GitFilesChanged.Set(stopped) : stopped;
                }
                recycled.Add(path);
            }
            var output = await _service.DiscardAsync(root, plan, token);
            return $"Discarded {summary}" + (recycled.Count > 0 ? $" {recycled.Count} moved to {RecycleBin.Name}." : "") + (output.Length > 0 ? "\n" + output : "");
        }, cancel, changesWorkspaceFiles: true);
    }

    /// <summary>
    /// Says what a discard did before a file could not be recycled. New files already recycled are unstaged too, so none is left
    /// staged without its working copy; nothing else is discarded.
    /// </summary>
    private async Task<string> StoppedPartWayAsync(string root, GitDiscardPlan plan, IReadOnlyList<string> recycled, string failed, Exception exception)
    {
        var text = $"{failed} could not be moved to {RecycleBin.Name}, so the discard stopped there: {exception.Message}";
        if (recycled.Count == 0) return text + "\n\nNothing was discarded.";
        var unstage = plan.RemoveFromIndex.Intersect(recycled, StringComparer.Ordinal).ToList();
        var unstaged = "";
        if (unstage.Count > 0)
        {
            try
            {
                await _service.DiscardAsync(root, new GitDiscardPlan([], [], unstage, [], []), CancellationToken.None);
                unstaged = " (new files among them were unstaged)";
            }
            catch (Exception git) when (git is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
            {
                unstaged = $" (new files among them are still staged: {git.Message})";
            }
        }
        return text + $"\n\nAlready moved to {RecycleBin.Name}{unstaged}:\n{ListOf(recycled)}\n\nNo other file was changed.";
    }

    // ------------------------------------------------------------------ Lines

    private bool CanUseLines(PatchSelection? lines, bool staged) =>
        CanOperate() && lines is not null && SelectedChange is { IsConflict: false } && SelectedChangeIsStaged == staged && CurrentDiff is { HasVersions: true };

    private bool CanStageCurrentChange() => CanUseLines(CurrentChangeLines, staged: false);
    private bool CanUnstageCurrentChange() => CanUseLines(CurrentChangeLines, staged: true);
    private bool CanStageSelectedLines() => CanUseLines(DiffSelection, staged: false);
    private bool CanUnstageSelectedLines() => CanUseLines(DiffSelection, staged: true);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStageCurrentChange))]
    private Task StageCurrentChangeAsync(CancellationToken cancel) => ApplyLinesAsync(CurrentChangeLines!, staged: false, discard: false, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStageCurrentChange))]
    private Task DiscardCurrentChangeAsync(CancellationToken cancel) => ApplyLinesAsync(CurrentChangeLines!, staged: false, discard: true, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUnstageCurrentChange))]
    private Task UnstageCurrentChangeAsync(CancellationToken cancel) => ApplyLinesAsync(CurrentChangeLines!, staged: true, discard: false, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStageSelectedLines))]
    private Task StageSelectedLinesAsync(CancellationToken cancel) => ApplyLinesAsync(DiffSelection!, staged: false, discard: false, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStageSelectedLines))]
    private Task DiscardSelectedLinesAsync(CancellationToken cancel) => ApplyLinesAsync(DiffSelection!, staged: false, discard: true, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUnstageSelectedLines))]
    private Task UnstageSelectedLinesAsync(CancellationToken cancel) => ApplyLinesAsync(DiffSelection!, staged: true, discard: false, cancel);

    private Task ApplyLinesAsync(PatchSelection lines, bool staged, bool discard, CancellationToken cancel)
    {
        var change = SelectedChange!;
        var shown = CurrentDiff!;
        var label = (discard ? "Discard" : staged ? "Unstage" : "Stage") + " lines of " + change.Path;
        // Staging only reads the working file, so documents are saved first; a discard asks before anything happens, then saves.
        return MutateAsync(label, async token =>
        {
            if (discard)
            {
                var removed = lines.OldLines.Count;
                var added = lines.NewLines.Count;
                var what = string.Join(" and ", new[] { removed > 0 ? $"{removed} removed line{(removed == 1 ? "" : "s")} come back" : null, added > 0 ? $"{added} added line{(added == 1 ? "" : "s")} are deleted" : null }.OfType<string>());
                if (!await ConfirmAsync("Discard these lines?", $"In {change.Path}, {what}. Other changes in the file stay.\n\nOpen documents are saved first. This cannot be undone from WpfStudio."))
                    throw new OperationCanceledException();
                if (!await ((IGitOperationHost)this).SaveOpenDocumentsAsync(token)) throw new InvalidOperationException("Nothing was discarded because open documents could not be saved.");
                await BeforeDiscardAsync([change.Path], token);
            }
            else if (!staged && !await ((IGitOperationHost)this).SaveOpenDocumentsAsync(token)) throw new InvalidOperationException("Nothing was staged because open documents could not be saved.");
            // The selection holds line numbers in the diff on screen. If saving (or anything else) changed either side since, the same
            // numbers could pick other lines, even ones with the same text, so both whole versions must still be what was shown.
            var now = await _service.GetDiffAsync(RepositoryRoot!, change, staged, token);
            if (!string.Equals(now.Before, shown.Before, StringComparison.Ordinal) || !string.Equals(now.After, shown.After, StringComparison.Ordinal))
                throw new InvalidOperationException($"{change.Path} changed since the diff was shown (saving open documents can change it), so nothing was {(discard ? "discarded" : staged ? "unstaged" : "staged")}. Look at the diff again and select the lines anew.");
            return await _service.ApplyLinesAsync(RepositoryRoot!, change, lines, staged, discard, token);
        }, cancel, changesWorkspaceFiles: discard);
    }
}
