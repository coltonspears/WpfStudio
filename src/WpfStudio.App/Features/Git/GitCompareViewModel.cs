using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>Something to compare the working tree with: a branch, a tag, or a commit.</summary>
public sealed record GitCompareTarget(string Label, string Reference, string Kind)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Compare tab: the working tree (staged or not) against a branch, tag or commit chosen from a list, for the whole repository or
/// one file. Each changed file opens beside its version there.
/// </summary>
public sealed partial class GitCompareViewModel(GitService service, IGitOperationHost host) : ObservableObject
{
    private CancellationTokenSource? _fileLoad;
    private string? _commit;

    public ObservableCollection<GitCompareTarget> Targets { get; } = [];
    public ObservableCollection<GitCommitFile> Files { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand))]
    public partial GitCompareTarget? Target { get; set; }

    /// <summary>Only this file (relative to the repository), as "Compare with…" on a file sets it; null for the whole repository.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPath))]
    [NotifyPropertyChangedFor(nameof(PathText))]
    public partial string? Path { get; set; }

    [ObservableProperty]
    public partial GitCommitFile? SelectedFile { get; set; }

    [ObservableProperty]
    public partial GitDiff? Diff { get; set; }

    [ObservableProperty]
    public partial string Heading { get; set; } = "Choose a branch, tag or commit to compare the working tree with.";

    public bool HasPath => Path is not null;
    public string PathText => Path is null ? "" : "Only " + Path;

    partial void OnSelectedFileChanged(GitCommitFile? value) => LoadFileAsync(value).Forget();

    /// <summary>Opens the tab on <paramref name="reference"/> (picked from the list when it is there) and, when given, one file; compares at once when there is a reference.</summary>
    internal void Open(string? reference, string? path)
    {
        Path = path?.Replace('\\', '/');
        if (Targets.Count == 0) Apply(host.Refs);
        if (!string.IsNullOrEmpty(reference))
        {
            var target = Targets.FirstOrDefault(t => t.Reference == reference || t.Label == reference);
            if (target is null)
            {
                target = new(reference.Length == 40 || reference.Length == 64 ? reference[..10] : reference, reference, "Commit");
                Targets.Insert(0, target);
            }
            Target = target;
            if (CompareCommand.CanExecute(null))
            {
                CompareCommand.ExecuteAsync(null).Forget();
            }
        }
        else
        {
            Files.Clear();
            Diff = null;
            Heading = "Choose a branch, tag or commit to compare " + (Path ?? "the working tree") + " with.";
        }
    }

    internal void Apply(IReadOnlyList<GitRefInfo> refs)
    {
        var selected = Target?.Reference;
        var commits = Targets.Where(t => t.Kind == "Commit").ToList();
        GitViewModel.Replace(Targets, refs.Select(r => new GitCompareTarget(r.Name, r.FullName, r.KindText)).Concat(commits));
        Target = Targets.FirstOrDefault(t => t.Reference == selected) ?? Target;
    }

    internal void NotifyCommands() => CompareCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private void ClearPath()
    {
        Path = null;
        if (CompareCommand.CanExecute(null))
        {
            CompareCommand.ExecuteAsync(null).Forget();
        }
    }

    private bool CanCompare() => host.CanOperate && Target is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCompare))]
    private Task CompareAsync(CancellationToken cancel)
    {
        var (target, path) = (Target!, Path);
        return host.RunAsync("Compare with " + target.Label, async token =>
        {
            var version = host.WorkspaceVersion;
            var (commit, files) = await service.CompareWithWorkingTreeAsync(host.RepositoryRoot!, target.Reference, path, token);
            if (version != host.WorkspaceVersion) return;
            _commit = commit;
            GitViewModel.Replace(Files, files);
            Heading = files.Count == 0 ? $"The working tree matches {target.Label}" + (path is null ? "." : $" for {path}.")
                : $"{files.Count} file{(files.Count == 1 ? "" : "s")} differ from {target.Label} ({commit[..8]})";
            SelectedFile = Files.FirstOrDefault();
            host.ReportStatus(Heading);
        }, cancel);
    }

    private async Task LoadFileAsync(GitCommitFile? file)
    {
        _fileLoad?.Cancel();
        if (file is null || _commit is not { } commit || host.RepositoryRoot is not { } root || Target is not { } target)
        {
            Diff = null;
            return;
        }
        var load = _fileLoad = new CancellationTokenSource();
        try
        {
            var diff = await service.GetWorkingCompareDiffAsync(root, commit, target.Label, file, load.Token);
            if (!load.IsCancellationRequested) Diff = diff;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (!load.IsCancellationRequested) Diff = new(file.Path, System.IO.Path.Combine(root, file.Path), "", Message: GitDiagnosticSanitizer.Redact(exception.Message));
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_fileLoad, load)) _fileLoad = null;
            load.Dispose();
        }
    }

    [RelayCommand]
    private void OpenFile(GitCommitFile? file)
    {
        if (file is null || host.RepositoryRoot is not { } root) return;
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, file.Path));
        if (File.Exists(full)) host.OpenFile(full);
        else host.ReportError("This file is not in the working tree.");
    }
}
