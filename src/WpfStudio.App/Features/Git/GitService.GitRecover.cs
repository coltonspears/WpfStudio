using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// Runs the Recover lost work window's Git commands the way every other Git command here runs: no shell, no prompts, literal
/// paths, output bounded, the process killed on cancel. Git's errors come back with credentials redacted.
/// </summary>
public sealed partial class GitService : IGitRecoverRunner
{
    async Task<GitRecoverRun> IGitRecoverRunner.RunAsync(string directory, IReadOnlyList<string> arguments, GitRecoverRunOptions options, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, arguments, cancellationToken, allowFailure: true, input: options.Input, readOnly: options.ReadOnly,
            noEditor: options.NoEditor, literalPathspecs: !options.StashPathspecs);
        return new(result.ExitCode, result.Output, GitDiagnosticSanitizer.Redact(result.Error));
    }
}
