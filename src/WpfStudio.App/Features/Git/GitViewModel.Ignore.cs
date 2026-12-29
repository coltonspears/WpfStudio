using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>Leaves new files out of the changes by adding a rule to <c>.gitignore</c>.</summary>
public sealed partial class GitViewModel
{
    // Git goes on following a file it already tracks, whatever .gitignore says.
    private bool CanIgnore(GitChange? change, GitIgnoreScope scope) =>
        CanUseChange(change) && change!.IndexStatus == '?' && GitIgnoreRules.RuleFor(change.Path, scope) is not null;

    private bool CanIgnoreFile(GitChange? change) => CanIgnore(change, GitIgnoreScope.File);

    private bool CanIgnoreFolder(GitChange? change) => CanIgnore(change, GitIgnoreScope.Folder);

    private bool CanIgnoreExtension(GitChange? change) => CanIgnore(change, GitIgnoreScope.Extension);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanIgnoreFile))]
    private Task IgnoreFileAsync(GitChange? change, CancellationToken cancel) => IgnoreAsync(change, GitIgnoreScope.File, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanIgnoreFolder))]
    private Task IgnoreFolderAsync(GitChange? change, CancellationToken cancel) => IgnoreAsync(change, GitIgnoreScope.Folder, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanIgnoreExtension))]
    private Task IgnoreExtensionAsync(GitChange? change, CancellationToken cancel) => IgnoreAsync(change, GitIgnoreScope.Extension, cancel);

    // Open documents are saved first: .gitignore may be one of them.
    private Task IgnoreAsync(GitChange? change, GitIgnoreScope scope, CancellationToken cancel) =>
        change is null || GitIgnoreRules.RuleFor(change.Path, scope) is not { } rule
            ? Task.CompletedTask
            : MutateAsync("Ignore", token => _service.IgnoreAsync(RepositoryRoot!, rule, token), cancel, save: true, changesWorkspaceFiles: true);
}
