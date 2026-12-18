using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>The Git calls the Worktrees section makes; the shell tests give it a fake.</summary>
public interface IGitWorktreeService
{
    /// <summary>Every worktree of the repository at <paramref name="root"/>, the main one first.</summary>
    Task<IReadOnlyList<GitWorktreeInfo>> ListWorktreesAsync(string root, CancellationToken cancellationToken);
    /// <summary>How many files are changed, staged or new in the worktree at <paramref name="worktreePath"/>.</summary>
    Task<int> CountWorktreeChangesAsync(string worktreePath, CancellationToken cancellationToken);
    /// <summary>
    /// Runs one <c>git worktree</c> command built by <see cref="GitWorktreeArguments"/> and returns what Git printed. A failure throws
    /// with Git's own message, credentials redacted.
    /// </summary>
    Task<string> RunWorktreeCommandAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public sealed partial class GitService : IGitWorktreeService
{
    public async Task<IReadOnlyList<GitWorktreeInfo>> ListWorktreesAsync(string root, CancellationToken cancellationToken)
    {
        var result = await RunAsync(root, GitWorktreeArguments.List(), cancellationToken, allowFailure: true, readOnly: true);
        // -z arrived in Git 2.36. An older Git refuses the switch; its newline form quotes a reason that needs it, which the parser undoes.
        if (result.ExitCode != 0 && (result.Error.Contains("unknown switch", StringComparison.OrdinalIgnoreCase) || result.Error.Contains("usage:", StringComparison.OrdinalIgnoreCase)))
            result = await RunAsync(root, GitWorktreeArguments.List(nul: false), cancellationToken, allowFailure: true, readOnly: true);
        return GitWorktreeListParser.Parse(result.EnsureSuccess().Output);
    }

    public async Task<int> CountWorktreeChangesAsync(string worktreePath, CancellationToken cancellationToken) =>
        GitWorktreeListParser.CountChanges((await RunAsync(worktreePath, GitWorktreeArguments.Status(), cancellationToken, readOnly: true)).Output);

    public async Task<string> RunWorktreeCommandAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        // Only worktree commands come through here; anything else has its own method with its own checks.
        if (arguments.Count < 2 || arguments[0] != "worktree") throw new ArgumentException("Only git worktree commands can be run here.", nameof(arguments));
        return (await RunAsync(root, arguments, cancellationToken)).Display;
    }
}
