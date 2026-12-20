using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Git;
using WpfStudio.Core.Inputs;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// The Branches tab: every local branch, remote branch and tag, filtered as typed, and what can be done with the selected one:
/// switch, check out a remote branch as a tracking branch, merge, delete (naming any commits that would be lost), rename,
/// set or remove the upstream, and start a new branch from it. The only free text is a new name, checked as it is typed.
/// </summary>
public sealed partial class GitBranchesViewModel(GitService service, IGitOperationHost host) : ObservableObject, IDisposable
{
    private IReadOnlyList<GitRefInfo> _all = [];
    private GitWorktreesViewModel? _worktrees;

    public ObservableCollection<GitRefInfo> VisibleRefs { get; } = [];

    /// <summary>Remote branches, for the upstream picker.</summary>
    public ObservableCollection<GitRefInfo> RemoteBranches { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyPropertyChangedFor(nameof(TrackingName))]
    public partial GitRefInfo? SelectedRef { get; set; }

    /// <summary>A new name for Rename or New branch from; checked with Git's rules as it is typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial bool SwitchToNewBranch { get; set; } = true;

    [ObservableProperty]
    public partial GitRefInfo? UpstreamChoice { get; set; }

    public bool HasSelection => SelectedRef is not null;

    public string SelectionText => SelectedRef is null ? "Select a branch or tag." : $"{SelectedRef.KindText} {SelectedRef.Name} · {SelectedRef.Details}";

    public string Heading => _all.Count == 0 ? "No branches" : $"{_all.Count(r => r.IsLocal)} local · {_all.Count(r => r.IsRemote)} remote · {_all.Count(r => r.IsTag)} tags";

    /// <summary>What Git would refuse about <see cref="NewName"/>; null when it is fine. Empty is not shown as a problem.</summary>
    public string? NameProblem => NewName.Trim().Length == 0 ? null : GitRefNameRules.Problem(NewName.Trim(), _all.Where(r => r.IsLocal).Select(r => r.Name));

    /// <summary>The local name a remote branch is checked out as: its name on the remote.</summary>
    public string TrackingName => SelectedRef is { IsRemote: true } remote ? remote.RemoteBranch : "";

    /// <summary>The Worktrees section, made when the tab first shows it; it reads nothing until its view is on screen.</summary>
    public GitWorktreesViewModel Worktrees => _worktrees ??= new(service, host);

    public void Dispose() => _worktrees?.Dispose();

    partial void OnFilterChanged(string value) => ApplyFilter();

    partial void OnSelectedRefChanged(GitRefInfo? value)
    {
        UpstreamChoice = value?.Upstream is { } upstream ? RemoteBranches.FirstOrDefault(r => r.Name == upstream) : null;
        NotifyCommands();
    }

    partial void OnNewNameChanged(string value)
    {
        NameChoices.NotifyTextChanged();
        NotifyCommands();
    }

    /// <summary>The folders the local branches are named under, which the new name box offers.</summary>
    public EditableChoices NameChoices => field ??= new(() => NewName, value => NewName = value);

    partial void OnUpstreamChoiceChanged(GitRefInfo? value) => SetUpstreamCommand.NotifyCanExecuteChanged();

    internal void Apply(IReadOnlyList<GitRefInfo> refs)
    {
        var selected = SelectedRef?.FullName;
        var upstream = UpstreamChoice?.FullName;
        _all = refs;
        GitViewModel.Replace(RemoteBranches, refs.Where(r => r.IsRemote).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase));
        ApplyFilter();
        SelectedRef = VisibleRefs.FirstOrDefault(r => r.FullName == selected);
        UpstreamChoice = RemoteBranches.FirstOrDefault(r => r.FullName == upstream) ?? UpstreamChoice;
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(NameProblem));
        NameChoices.Replace(ChoiceInputGit.BranchFolders(refs.Where(r => r.IsLocal).Select(r => r.Name)));
    }

    private void ApplyFilter()
    {
        var filter = Filter.Trim();
        var selected = SelectedRef;
        // Local branches first (the current one on top), then remote branches, then tags; newest commit first within each.
        GitViewModel.Replace(VisibleRefs, _all.Where(r => filter.Length == 0 || r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || r.Subject.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(r => r.Kind).ThenByDescending(r => r.IsHead));
        if (selected is not null && VisibleRefs.Contains(selected)) SelectedRef = selected;
    }

    internal void NotifyCommands()
    {
        foreach (var command in new IRelayCommand[] { SwitchCommand, CheckoutTrackingCommand, MergeCommand, DeleteCommand, RenameCommand, SetUpstreamCommand, UnsetUpstreamCommand, CreateBranchFromCommand })
            command.NotifyCanExecuteChanged();
    }

    private bool NameIsValid() => NewName.Trim().Length > 0 && NameProblem is null;
    private bool CanSwitch() => host.CanOperate && SelectedRef is { IsLocal: true, IsHead: false };

    private bool CanCheckoutTracking() => host.CanOperate && SelectedRef is { IsRemote: true } remote && !_all.Any(r => r.IsLocal && r.Name == remote.RemoteBranch)
        && GitRefNameRules.Problem(remote.RemoteBranch) is null;

    private bool CanMerge() => host.CanOperate && SelectedRef is { IsHead: false } && SelectedRef.Name != host.Branch;
    private bool CanDelete() => host.CanOperate && SelectedRef is { IsLocal: true, IsHead: false };
    private bool CanRename() => host.CanOperate && SelectedRef is { IsLocal: true } && NameIsValid();
    private bool CanSetUpstream() => host.CanOperate && SelectedRef is { IsLocal: true } && UpstreamChoice is not null && UpstreamChoice.Name != SelectedRef.Upstream;
    private bool CanUnsetUpstream() => host.CanOperate && SelectedRef is { IsLocal: true, Upstream: not null };
    private bool CanCreateBranchFrom() => host.CanOperate && SelectedRef is not null && NameIsValid();

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSwitch))]
    private Task SwitchAsync(CancellationToken cancel)
    {
        var branch = SelectedRef!.Name;
        return host.MutateAsync("Switch to " + branch, token => service.SwitchBranchAsync(host.RepositoryRoot!, branch, cancellationToken: token), cancel, changesWorkspaceFiles: true, save: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCheckoutTracking))]
    private Task CheckoutTrackingAsync(CancellationToken cancel)
    {
        var remote = SelectedRef!;
        return host.MutateAsync($"Check out {remote.Name}", token => service.CheckoutTrackingAsync(host.RepositoryRoot!, remote.Name, remote.RemoteBranch, token), cancel, changesWorkspaceFiles: true, save: true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanMerge))]
    private Task MergeAsync(CancellationToken cancel)
    {
        var source = SelectedRef!.Name;
        return host.MutateAsync($"Merge {source} into {host.Branch}", token => service.MergeAsync(host.RepositoryRoot!, source, token), cancel, changesWorkspaceFiles: true, save: true);
    }

    /// <summary>Deletes the local branch after confirming; when it has commits no other branch or tag has, they are named and a second, explicit confirmation is needed.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDelete))]
    private Task DeleteAsync(CancellationToken cancel)
    {
        var branch = SelectedRef!.Name;
        return host.MutateAsync("Delete branch " + branch, async token =>
        {
            var root = host.RepositoryRoot!;
            var lost = await service.GetUniqueCommitsAsync(root, branch, token);
            // Remote branches are known only as last fetched: one may be gone on the server, and Fetch and prune then drops its commits here.
            var remoteOnly = lost.Count == 0 ? await service.GetRemoteOnlyHoldersAsync(root, branch, token) : [];
            var kept = lost.Count > 0 ? ""
                : remoteOnly.Count > 0 ? $" Some of its commits are on no other local branch or tag, only on {string.Join(", ", remoteOnly)} as last fetched. They stay in this repository while that remote branch does; if it was deleted on the server, Fetch and prune removes them."
                : " Every commit on it is also on another local branch or tag, so nothing is lost.";
            if (!await host.ConfirmAsync("Delete branch?", $"Delete the local branch \"{branch}\"?" + kept))
                throw new OperationCanceledException();
            if (lost.Count > 0 && !await host.ConfirmAsync("Delete unmerged commits?",
                    $"\"{branch}\" has {lost.Count}{(lost.Count >= 50 ? "+" : "")} commit{(lost.Count == 1 ? "" : "s")} that no other branch or tag has. Deleting it loses them:\n\n{GitViewModel.ListOf(lost)}\n\nDelete the branch and these commits?"))
                throw new OperationCanceledException();
            var output = await service.DeleteBranchAsync(root, branch, token);
            SelectedRef = null;
            return output;
        }, cancel, changesWorkspaceFiles: false, save: false);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRename))]
    private Task RenameAsync(CancellationToken cancel)
    {
        var (branch, name) = (SelectedRef!.Name, NewName.Trim());
        return host.MutateAsync($"Rename {branch} to {name}", async token =>
        {
            var output = await service.RenameBranchAsync(host.RepositoryRoot!, branch, name, token);
            NewName = "";
            return output.Length > 0 ? output : $"Renamed {branch} to {name}. Its upstream, if any, is unchanged.";
        }, cancel, changesWorkspaceFiles: false, save: false);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSetUpstream))]
    private Task SetUpstreamAsync(CancellationToken cancel)
    {
        var (branch, upstream) = (SelectedRef!.Name, UpstreamChoice!.Name);
        return host.MutateAsync($"Track {upstream}", token => service.SetUpstreamAsync(host.RepositoryRoot!, branch, upstream, token), cancel, changesWorkspaceFiles: false, save: false);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUnsetUpstream))]
    private Task UnsetUpstreamAsync(CancellationToken cancel)
    {
        var branch = SelectedRef!.Name;
        return host.MutateAsync("Stop tracking", async token =>
        {
            var output = await service.SetUpstreamAsync(host.RepositoryRoot!, branch, null, token);
            return output.Length > 0 ? output : $"{branch} no longer has an upstream.";
        }, cancel, changesWorkspaceFiles: false, save: false);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreateBranchFrom))]
    private Task CreateBranchFromAsync(CancellationToken cancel)
    {
        var (start, name, switchTo) = (SelectedRef!.FullName, NewName.Trim(), SwitchToNewBranch);
        return host.MutateAsync($"Create {name} from {SelectedRef!.Name}", async token =>
        {
            var output = await service.CreateBranchAsync(host.RepositoryRoot!, name, start, switchTo, token);
            NewName = "";
            return output.Length > 0 ? output : $"Created {name}.";
        }, cancel, changesWorkspaceFiles: switchTo, save: switchTo);
    }
}
