using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Session;

namespace WpfStudio.App.Features.Workbench;

/// <summary>What the solution switcher asks of the shell.</summary>
public interface ISolutionSwitcherHost
{
    /// <summary>The solutions and projects opened last, the latest first; the one that is open comes first.</summary>
    ObservableCollection<string> RecentWorkspaces { get; }
    string? WorkspacePath { get; }
    CancellationToken Lifetime { get; }
    /// <summary>Opens a workspace in this window, asking about unsaved files first.</summary>
    Task OpenWorkspaceHereAsync(string path);
    /// <summary>Starts another WpfStudio on the workspace; throws when it cannot start.</summary>
    void OpenWorkspaceInNewWindow(string path);
    /// <summary>The remembered list changed by hand: write it.</summary>
    void RecentWorkspacesEdited();
    void ReportStatus(string status);
    void ReportBackgroundFault(Exception fault);
}

/// <summary>A solution or project to move to. The branch its folder is on is read after the list shows; it tells worktrees of one solution apart.</summary>
public sealed partial class SolutionRow(string path, bool isCurrent, bool isRecent) : ObservableObject
{
    public string FullPath { get; } = path;
    public string Name { get; } = Path.GetFileNameWithoutExtension(path);
    public string Folder { get; } = Path.GetDirectoryName(path) ?? "";
    public string Kind { get; } = Path.GetExtension(path).TrimStart('.');
    public bool IsCurrent { get; } = isCurrent;
    /// <summary>Opened before, as opposed to found in the repository of the one that is open.</summary>
    public bool IsRecent { get; } = isRecent;
    public string Group => IsRecent ? "RECENT" : "IN THIS REPOSITORY";
    public bool CanForget => IsRecent && !IsCurrent;

    [ObservableProperty]
    public partial string? Branch { get; set; }
}

/// <summary>
/// The quick way from one solution to another: the ones opened lately and the others in this repository, filtered as typed. It opens
/// with the previous solution selected, so the shortcut followed by Enter goes back and forth between two.
/// </summary>
public sealed partial class SolutionSwitcherViewModel(ISolutionSwitcherHost host) : ObservableObject, IDisposable
{
    private IReadOnlyList<SolutionRow> _all = [];
    private CancellationTokenSource? _load;

    public ObservableCollection<SolutionRow> Solutions { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenInNewWindowCommand))]
    public partial SolutionRow? Selected { get; set; }

    /// <summary>What to say in place of the list when it is empty.</summary>
    public string? EmptyText => Solutions.Count > 0
        ? null
        : _all.Count == 0
            ? "Solutions and projects you open are listed here, so you can come back to them."
            : "No solution has that in its name or folder.";

    [RelayCommand]
    private void Show() => IsOpen = true;

    [RelayCommand]
    private void Close() => IsOpen = false;

    partial void OnIsOpenChanged(bool value)
    {
        _load?.Cancel();
        if (!value) return;
        _load = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        var current = host.WorkspacePath;
        _all = [.. host.RecentWorkspaces.Select(path => new SolutionRow(path, Same(path, current), isRecent: true))];
        Filter = "";
        ShowMatches();
        LoadAsync(current, _load.Token).Forget(host.ReportBackgroundFault);
    }

    partial void OnFilterChanged(string value) => ShowMatches();

    /// <summary>Adds the repository's other solutions and each row's branch, which take reading the disk.</summary>
    private async Task LoadAsync(string? current, CancellationToken token)
    {
        try
        {
            if (current is not null)
            {
                var nearby = await Task.Run(() => NearbySolutions.Find(current, token), token);
                var known = _all.Select(row => row.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var added = nearby.Where(path => !known.Contains(path)).Select(path => new SolutionRow(path, Same(path, current), isRecent: false)).ToList();
                if (added.Count > 0)
                {
                    _all = [.. _all, .. added];
                    ShowMatches();
                }
            }
            foreach (var row in _all)
                row.Branch = await Task.Run(() => SessionGitHead.FindHeadFile(row.FullPath) is { } head ? SessionGitHead.Describe(head) : null, token);
            // What was typed in the meantime could not be looked for in the branches.
            if (Filter.Length > 0) ShowMatches();
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Every word typed has to be in the name, the folder or the branch.</summary>
    private void ShowMatches()
    {
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = Selected;
        Solutions.Clear();
        foreach (var row in _all.Where(row => words.All(word => Holds(row.FullPath, word) || Holds(row.Branch, word)))) Solutions.Add(row);
        // The previous solution, not the one that is open: moving there is what the list was opened for.
        Selected = selected is { IsCurrent: false } && Solutions.Contains(selected) ? selected : Solutions.FirstOrDefault(row => !row.IsCurrent) ?? Solutions.FirstOrDefault();
        OnPropertyChanged(nameof(EmptyText));
    }

    private static bool Holds(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
    private static bool Same(string path, string? other) => string.Equals(path, other, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int delta)
    {
        if (Solutions.Count > 0) Selected = Solutions[Math.Clamp((Selected is null ? -1 : Solutions.IndexOf(Selected)) + delta, 0, Solutions.Count - 1)];
    }

    private bool CanOpen(SolutionRow? row) => (row ?? Selected) is not null;

    /// <summary>Opens the row, or the selected one, in this window; the one already open just closes the list.</summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync(SolutionRow? row)
    {
        if ((row ?? Selected) is not { } chosen) return;
        IsOpen = false;
        if (chosen.IsCurrent) return;
        if (!await StillThereAsync(chosen)) return;
        await host.OpenWorkspaceHereAsync(chosen.FullPath);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenInNewWindowAsync(SolutionRow? row)
    {
        if ((row ?? Selected) is not { } chosen) return;
        IsOpen = false;
        if (!await StillThereAsync(chosen)) return;
        try
        {
            host.OpenWorkspaceInNewWindow(chosen.FullPath);
            host.ReportStatus($"Opening {chosen.Name} in a new window…");
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            host.ReportStatus("Another window could not start: " + exception.Message);
        }
    }

    private async Task<bool> StillThereAsync(SolutionRow row)
    {
        if (await Task.Run(() => File.Exists(row.FullPath))) return true;
        Remove(row);
        host.ReportStatus($"{row.FullPath} is no longer there, so it was taken off the list");
        return false;
    }

    /// <summary>Takes a solution off the list; nothing on disk changes.</summary>
    [RelayCommand]
    private void Forget(SolutionRow? row)
    {
        if (row is { CanForget: true }) Remove(row);
    }

    private void Remove(SolutionRow row)
    {
        _all = [.. _all.Where(other => !ReferenceEquals(other, row))];
        ShowMatches();
        if (host.RecentWorkspaces.Remove(row.FullPath)) host.RecentWorkspacesEdited();
    }

    public void Dispose() => _load?.Cancel();
}
