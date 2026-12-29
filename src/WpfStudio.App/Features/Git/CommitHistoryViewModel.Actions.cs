using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// What the History tab does with a commit (cherry-pick, revert, reset, branch or tag here, compare with the working tree) and its
/// search through all history by message, author, file (following renames) or changed text.
/// </summary>
public sealed partial class CommitHistoryViewModel
{
    public const int SearchLimit = 200;

    // The commits the last search found, shown instead of the loaded history until the search text or kind changes.
    private IReadOnlyList<GitCommit>? _searchResults;
    private string _searchDescription = "";

    public IReadOnlyList<GitChoice<GitHistorySearchKind>> SearchKinds { get; } =
        [.. new[] { GitHistorySearchKind.Loaded, GitHistorySearchKind.Message, GitHistorySearchKind.Author, GitHistorySearchKind.Path, GitHistorySearchKind.Lines, GitHistorySearchKind.Text }
            .Select(kind => new GitChoice<GitHistorySearchKind>(kind, GitWorkflow.HistorySearchText(kind)))];
    /// <summary>What the filter box searches: the loaded commits as you type, or all history when Enter is pressed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SearchPlaceholder)), NotifyCanExecuteChangedFor(nameof(SearchHistoryCommand))]
    public partial GitHistorySearchKind SearchKind { get; set; }
    [ObservableProperty] public partial bool IsSearchResult { get; set; }

    public string SearchPlaceholder => SearchKind == GitHistorySearchKind.Loaded
        ? "Filter loaded commits"
        : $"Search all history by {GitWorkflow.HistorySearchText(SearchKind).ToLowerInvariant()}, then press Enter";

    /// <summary>The heading while a search is chosen or shown; null for the loaded history.</summary>
    private string? SearchHeading => _searchResults is not null
        ? $"{_searchResults.Count}{(_searchResults.Count >= SearchLimit ? "+" : "")} commit{(_searchResults.Count == 1 ? "" : "s")} {_searchDescription}"
        : SearchKind != GitHistorySearchKind.Loaded ? "Press Enter to search all history" : null;

    /// <summary>The authors of the loaded commits, most commits first, which an author search offers instead of typing a name.</summary>
    public IReadOnlyList<string> Authors { get; private set; } = [];
    public bool IsAuthorSearch => SearchKind == GitHistorySearchKind.Author;
    /// <summary>The author picked from <see cref="Authors"/>: it fills the search box and searches all history for that author.</summary>
    [ObservableProperty] public partial string? ChosenAuthor { get; set; }

    partial void OnSearchKindChanged(GitHistorySearchKind value)
    {
        ChosenAuthor = null;
        OnPropertyChanged(nameof(IsAuthorSearch));
        ResetSearch();
    }

    partial void OnChosenAuthorChanged(string? value)
    {
        if (value is null) return;
        HistoryFilter = value;
        if (SearchHistoryCommand.CanExecute(null)) SearchHistoryCommand.ExecuteAsync(null).Forget();
    }

    /// <summary>Reads the authors again after the loaded commits change; the list is kept when they are the same.</summary>
    private void ReadAuthors()
    {
        var authors = ChoiceInputGit.Authors(History.Select(commit => commit.Author));
        if (authors.SequenceEqual(Authors, StringComparer.Ordinal)) return;
        Authors = authors;
        OnPropertyChanged(nameof(Authors));
    }

    private void ResetSearch()
    {
        if (_searchResults is null && !IsSearchResult) { ApplyHistoryFilter(); return; }
        _searchResults = null;
        IsSearchResult = false;
        LoadMoreHistoryCommand.NotifyCanExecuteChanged();
        ApplyHistoryFilter();
    }

    private bool CanSearchHistory() => host.CanOperate && SearchKind != GitHistorySearchKind.Loaded && HistoryFilter.Trim().Length > 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSearchHistory))]
    private Task SearchHistoryAsync(CancellationToken cancel)
    {
        var (kind, text) = (SearchKind, HistoryFilter.Trim());
        return host.RunAsync("Search history", async token =>
        {
            var version = host.WorkspaceVersion;
            var found = await service.SearchHistoryAsync(host.RepositoryRoot!, kind, text, SearchLimit, token);
            if (version != host.WorkspaceVersion || kind != SearchKind || text != HistoryFilter.Trim()) return;
            _searchResults = found;
            _searchDescription = kind switch
            {
                GitHistorySearchKind.Message => $"with \"{text}\" in the message",
                GitHistorySearchKind.Author => $"by authors matching \"{text}\"",
                GitHistorySearchKind.Path => $"changing {text} (following renames)",
                GitHistorySearchKind.Lines => $"changing {text}",
                _ => $"adding or removing \"{text}\"",
            };
            IsSearchResult = true;
            LoadMoreHistoryCommand.NotifyCanExecuteChanged();
            ApplyHistoryFilter();
            host.ReportStatus(SearchHeading!);
        }, cancel);
    }

    /// <summary>Shows every commit that changed <paramref name="relativePath"/>, following renames.</summary>
    internal void ShowFileHistory(string relativePath)
    {
        host.ShowHistoryTab();
        SearchKind = GitHistorySearchKind.Path;
        HistoryFilter = relativePath.Replace('\\', '/');
        if (SearchHistoryCommand.CanExecute(null)) SearchHistoryCommand.ExecuteAsync(null).Forget();
    }

    /// <summary>Shows every commit that changed lines of a file, wherever they stood in it then.</summary>
    /// <param name="relativePath">The file's path in the repository.</param>
    /// <param name="first">The first line in the last commit's version of the file, counted from 1.</param>
    /// <param name="last">The last line.</param>
    internal Task ShowLineHistoryAsync(string relativePath, int first, int last)
    {
        host.ShowHistoryTab();
        SearchKind = GitHistorySearchKind.Lines;
        HistoryFilter = $"{relativePath.Replace('\\', '/')}:{first}-{last}";
        return SearchHistoryCommand.CanExecute(null) ? SearchHistoryCommand.ExecuteAsync(null) : Task.CompletedTask;
    }

    /// <summary>Shows a commit that is not necessarily in the loaded history, such as a stash.</summary>
    internal void ShowCommit(GitCommit commit)
    {
        if (host.RepositoryRoot is null) return;
        host.ShowHistoryTab();
        SelectedCommit = VisibleHistory.FirstOrDefault(existing => existing.Id == commit.Id) ?? commit;
    }

    internal void NotifyActionCommands()
    {
        foreach (var command in new IRelayCommand[]
        {
            SearchHistoryCommand, CherryPickCommand, RevertCommand, ResetSoftCommand, ResetMixedCommand, ResetHardCommand,
            BranchHereCommand, TagHereCommand, CreateRefCommand, CompareWithWorkingTreeCommand,
        })
            command.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ Commit actions

    private bool CanAct(GitCommit? commit) => host.CanOperate && (commit ?? SelectedCommit) is not null;
    private GitCommit Target(GitCommit? commit) => commit ?? SelectedCommit!;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAct))]
    private Task CherryPickAsync(GitCommit? commit, CancellationToken cancel)
    {
        var target = Target(commit);
        return host.MutateAsync($"Cherry-pick {target.ShortId}", token =>
            service.CherryPickAsync(host.RepositoryRoot!, target.Id, target.ParentCount > 1, token), cancel, changesWorkspaceFiles: true, save: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAct))]
    private Task RevertAsync(GitCommit? commit, CancellationToken cancel)
    {
        var target = Target(commit);
        return host.MutateAsync($"Revert {target.ShortId}", token =>
            service.RevertAsync(host.RepositoryRoot!, target.Id, target.ParentCount > 1, token), cancel, changesWorkspaceFiles: true, save: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAct))]
    private Task ResetSoftAsync(GitCommit? commit, CancellationToken cancel) => ResetAsync(GitResetMode.Soft, Target(commit), cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAct))]
    private Task ResetMixedAsync(GitCommit? commit, CancellationToken cancel) => ResetAsync(GitResetMode.Mixed, Target(commit), cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAct))]
    private Task ResetHardAsync(GitCommit? commit, CancellationToken cancel) => ResetAsync(GitResetMode.Hard, Target(commit), cancel);

    /// <summary>
    /// Moves the current branch to <paramref name="target"/> after naming the commits it leaves. A hard reset asks a second time,
    /// naming the files whose uncommitted changes it discards, saves open documents, and lets the shell keep a copy first.
    /// </summary>
    private Task ResetAsync(GitResetMode mode, GitCommit target, CancellationToken cancel)
    {
        var name = mode.ToString().ToLowerInvariant();
        return host.MutateAsync($"Reset ({name}) to {target.ShortId}", async token =>
        {
            var root = host.RepositoryRoot!;
            // A hard reset discards what is on disk, so open documents are saved first and the files it names are read afterwards:
            // an edit that was only in the editor is then among them, asked about and shown to the before-discard hook.
            if (mode == GitResetMode.Hard && !await host.SaveOpenDocumentsAsync(token))
                throw new InvalidOperationException("Save or close the open documents first, so the reset does not overwrite unsaved work.");
            var impact = await service.GetResetImpactAsync(root, target.Id, token);
            if (mode == GitResetMode.Hard && impact.Overwritten.Count > 0)
                throw new InvalidOperationException($"A hard reset to {target.ShortId} would write over {impact.Overwritten.Count} file{(impact.Overwritten.Count == 1 ? "" : "s")} Git does not track (untracked or ignored):\n{GitViewModel.ListOf(impact.Overwritten)}\nMove or rename them first.");
            var leaving = impact.Commits.Count == 0
                ? $"No commits leave {host.Branch}."
                : $"{impact.Commits.Count}{(impact.Commits.Count >= 50 ? "+" : "")} commit{(impact.Commits.Count == 1 ? "" : "s")} leave {host.Branch}:\n{GitViewModel.ListOf(impact.Commits)}";
            var kept = mode switch
            {
                GitResetMode.Soft => "Their changes stay staged.",
                GitResetMode.Mixed => "Their changes stay in your working files, unstaged.",
                _ => "Their changes are removed from your working files.",
            };
            var pushed = impact.PushedTo is null ? "" : $"\n\nThese commits are on {impact.PushedTo}. Pushing the branch afterwards needs a force push, which rewrites it for everyone.";
            if (!await host.ConfirmAsync($"Reset {host.Branch} ({name})", $"Move {host.Branch} to {target.ShortId} \"{target.Subject}\"?\n\n{leaving}\n{kept}{pushed}"))
                throw new OperationCanceledException();
            if (mode == GitResetMode.Hard)
            {
                if (impact.ChangedFiles.Count > 0 && !await host.ConfirmAsync("Discard uncommitted changes",
                        $"A hard reset also discards the uncommitted changes in {impact.ChangedFiles.Count} file{(impact.ChangedFiles.Count == 1 ? "" : "s")}, including edits in open documents, which were just saved:\n{GitViewModel.ListOf(impact.ChangedFiles)}\n\nGit cannot bring them back. Untracked and ignored files are kept."))
                    throw new OperationCanceledException();
                await host.BeforeDiscardAsync([.. impact.ChangedFiles.Select(path => System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path)))], token);
            }
            return await service.ResetAsync(root, mode, target.Id, token);
        }, cancel, changesWorkspaceFiles: mode != GitResetMode.Soft, save: false);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void CompareWithWorkingTree(GitCommit? commit) => host.ShowCompare(Target(commit).Id, null);

    /// <summary>The commit's version of one file against the working tree.</summary>
    [RelayCommand]
    private void CompareFileWithWorkingTree(GitCommitFile? file)
    {
        if (file is not null && CommitDetails is { } details && file.Status != 'D') host.ShowCompare(details.Id, file.Path);
    }

    [RelayCommand]
    private void ShowCommitFileHistory(GitCommitFile? file) { if (file is not null) ShowFileHistory(file.Path); }

    // ------------------------------------------------------------------ Branch or tag here

    /// <summary>"branch" or "tag" while the inline form for a new one at <see cref="RefCommit"/> is open; null when closed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRefFormOpen), nameof(IsTagForm), nameof(RefFormTitle), nameof(RefProblem)), NotifyCanExecuteChangedFor(nameof(CreateRefCommand))]
    public partial string? RefKind { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RefFormTitle))] public partial GitCommit? RefCommit { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RefProblem)), NotifyCanExecuteChangedFor(nameof(CreateRefCommand))] public partial string RefName { get; set; } = "";
    /// <summary>For a tag: its message; an annotated tag when set, a lightweight one when empty.</summary>
    [ObservableProperty] public partial string RefMessage { get; set; } = "";
    /// <summary>For a branch: switch to it once created.</summary>
    [ObservableProperty] public partial bool SwitchToNewRef { get; set; } = true;

    public bool IsRefFormOpen => RefKind is not null;
    public bool IsTagForm => RefKind == "tag";
    public string RefFormTitle => RefCommit is null ? "" : $"New {RefKind} at {RefCommit.ShortId} \"{RefCommit.Subject}\"";
    /// <summary>Why the name cannot be used, shown as it is typed; null when it can.</summary>
    public string? RefProblem => RefKind is null || RefName.Length == 0 ? null
        : GitRefNameRules.Problem(RefName, host.Refs.Where(r => IsTagForm ? r.IsTag : r.IsLocal).Select(r => r.Name), RefKind);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void BranchHere(GitCommit? commit) => OpenRefForm("branch", Target(commit));
    [RelayCommand(CanExecute = nameof(CanAct))]
    private void TagHere(GitCommit? commit) => OpenRefForm("tag", Target(commit));

    private void OpenRefForm(string kind, GitCommit commit)
    {
        RefCommit = commit;
        RefName = "";
        RefMessage = "";
        RefKind = kind;
    }

    [RelayCommand] private void CancelRef() { RefKind = null; RefCommit = null; }

    private bool CanCreateRef() => host.CanOperate && RefKind is not null && RefCommit is not null && RefName.Trim().Length > 0 && RefProblem is null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreateRef))]
    private async Task CreateRefAsync(CancellationToken cancel)
    {
        var (kind, commit, name, message, switchTo) = (RefKind!, RefCommit!, RefName.Trim(), RefMessage.Trim(), SwitchToNewRef);
        var created = false;
        await host.MutateAsync(kind == "tag" ? $"Create tag {name}" : $"Create branch {name}", async token =>
        {
            var output = kind == "tag"
                ? await service.CreateTagAsync(host.RepositoryRoot!, name, commit.Id, message.Length == 0 ? null : message, token)
                : await service.CreateBranchAsync(host.RepositoryRoot!, name, commit.Id, switchTo, token);
            created = true;
            return output;
        }, cancel, changesWorkspaceFiles: kind == "branch" && switchTo, save: kind == "branch" && switchTo);
        if (created) CancelRef();
    }
}
