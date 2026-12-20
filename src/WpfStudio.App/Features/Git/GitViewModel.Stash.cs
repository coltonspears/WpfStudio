using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>The Stashes tab: put changes aside with a message, and apply, pop, drop or look at what each stash holds.</summary>
public sealed partial class GitViewModel
{
    public ObservableCollection<GitStash> Stashes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyStashCommand))]
    [NotifyCanExecuteChangedFor(nameof(PopStashCommand))]
    [NotifyCanExecuteChangedFor(nameof(DropStashCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowStashCommand))]
    public partial GitStash? SelectedStash { get; set; }

    [ObservableProperty]
    public partial string StashMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool StashIncludeUntracked { get; set; }

    [ObservableProperty]
    public partial bool StashKeepStaged { get; set; }

    public string StashesHeading => Stashes.Count == 0 ? "No stashes" : $"{Stashes.Count} stash{(Stashes.Count == 1 ? "" : "es")}";

    private void ApplyStashes(IReadOnlyList<GitStash> stashes)
    {
        var selected = SelectedStash;
        Replace(Stashes, stashes);
        SelectedStash = selected is null ? null : Stashes.FirstOrDefault(stash => stash.Id == selected.Id);
        OnPropertyChanged(nameof(StashesHeading));
    }

    private void NotifyStashCommands()
    {
        foreach (var command in new IRelayCommand[] { StashChangesCommand, ApplyStashCommand, PopStashCommand, DropStashCommand, ShowStashCommand })
            command.NotifyCanExecuteChanged();
    }

    private bool CanStash() => CanOperate() && (Staged.Count > 0 || Unstaged.Count > 0);
    private bool CanUseStash() => CanOperate() && SelectedStash is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanStash))]
    private Task StashChangesAsync(CancellationToken cancel)
    {
        var (message, untracked, keepStaged) = (StashMessage, StashIncludeUntracked, StashKeepStaged);
        return MutateAsync("Stash changes", async token =>
        {
            var output = await _service.StashAsync(RepositoryRoot!, message, untracked, keepStaged, token);
            StashMessage = "";
            return output;
        }, cancel, save: true, changesWorkspaceFiles: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUseStash))]
    private Task ApplyStashAsync(CancellationToken cancel) => ApplyOrPopAsync(pop: false, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUseStash))]
    private Task PopStashAsync(CancellationToken cancel) => ApplyOrPopAsync(pop: true, cancel);

    private Task ApplyOrPopAsync(bool pop, CancellationToken cancel)
    {
        var stash = SelectedStash!;
        return MutateAsync((pop ? "Pop " : "Apply ") + stash.Selector, async token =>
        {
            var output = await _service.ApplyStashAsync(RepositoryRoot!, stash, pop, token);
            // Conflicted files show in Changes, with Resolve conflicts on each.
            if (output.Contains("conflicts with your files", StringComparison.Ordinal)) SelectedTab = ChangesTab;
            return output;
        }, cancel, save: true, changesWorkspaceFiles: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUseStash))]
    private Task DropStashAsync(CancellationToken cancel)
    {
        var stash = SelectedStash!;
        return MutateAsync("Drop " + stash.Selector, async token =>
        {
            var files = stash.Files.Count == 0 ? "" : "\n\n" + ListOf(stash.Files);
            if (!await ConfirmAsync("Drop this stash?", $"\"{stash.Message}\" ({stash.Details}) will be deleted with the changes it holds.{files}\n\nGit can sometimes recover a dropped stash from the terminal, but WpfStudio cannot."))
                throw new OperationCanceledException();
            return await _service.DropStashAsync(RepositoryRoot!, stash, token);
        }, cancel);
    }

    /// <summary>Shows the stash in History like a commit: its files, each compared with the commit it was made on.</summary>
    [RelayCommand(CanExecute = nameof(CanUseStash))]
    private void ShowStash()
    {
        var stash = SelectedStash!;
        CommitHistory.ShowCommit(new GitCommit(stash.Id, stash.Id[..Math.Min(8, stash.Id.Length)], "Stash", stash.Date, stash.Message, "", 2));
    }
}
