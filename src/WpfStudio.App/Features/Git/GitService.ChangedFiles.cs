using System.ComponentModel;
using System.IO;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

public sealed partial class GitService
{
    /// <summary>
    /// The files that differ from the last commit in the repository around <paramref name="workspacePath"/>: staged, unstaged, new and
    /// deleted ones, and both names of a renamed one, as full paths. Null outside a repository, or when Git cannot be run. It only reads.
    /// </summary>
    public async Task<IReadOnlyList<string>?> GetChangedFilesAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var directory = Directory.Exists(workspacePath) ? workspacePath : Path.GetDirectoryName(workspacePath);
        if (directory is null || !Directory.Exists(directory)) return null;
        GitResult top, status;
        try
        {
            top = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true, readOnly: true);
            if (top.ExitCode != 0) return null;
            var root = Path.GetFullPath(top.Output.TrimEnd('\r', '\n'));
            status = await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken, allowFailure: true, readOnly: true);
            if (status.ExitCode != 0) return null;
            return [.. GitOutput.ParseStatus(status.Output).SelectMany(change => change.OriginalPath is { } original ? [change.Path, original] : new[] { change.Path })
                .Select(path => Path.GetFullPath(Path.Combine(root, path))).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Win32Exception) { return null; } // Git is not installed.
        catch (GitOutputLimitException) { return null; } // More changes than are worth narrowing down.
    }
}
