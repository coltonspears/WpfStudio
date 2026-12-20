namespace WpfStudio.App.Features.Git;

/// <summary>Sent when a Git operation host changes repository root, current branch, or busy state.</summary>
public sealed record GitRepositoryChangedMessage(
    IGitOperationHost Source,
    string? PropertyName = null);
