using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// What the Hotspots tab of Code metrics read from Git: the repository's root and its change history, or, when there is none to
/// read, <paramref name="Message"/> saying why (not a repository, Git missing, no commits yet).
/// </summary>
public sealed record CodeMetricHistoryRead(string? RepositoryRoot, CodeMetricChangeHistory? History, string? Message = null);

public sealed partial class GitService
{
    /// <summary>
    /// Commits per file of the repository holding <paramref name="workspacePath"/> since <paramref name="since"/> (all time when null), from
    /// one <c>git log</c> for the whole repository. The output is parsed as Git writes it, so it is not bound by the 2 MiB limit of
    /// the other commands, and a long history is never held as one string. Asked for only by the user, from the Hotspots tab.
    /// </summary>
    public async Task<CodeMetricHistoryRead> ReadChangeHistoryAsync(string? workspacePath, DateTimeOffset? since, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return new(null, null, "Open a solution or project to rank its code by change history.");
        var directory = Directory.Exists(workspacePath) ? workspacePath : System.IO.Path.GetDirectoryName(workspacePath);
        if (directory is null || !Directory.Exists(directory)) return new(null, null, "The workspace folder is no longer available.");
        GitResult discovery;
        try
        {
            discovery = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true, readOnly: true);
        }
        catch (Win32Exception)
        {
            return new(null, null, "Git was not found, so there is no change history to rank by. Install Git for Windows, then restart WpfStudio.");
        }
        if (discovery.ExitCode != 0)
        {
            if (discovery.Error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
                return new(null, null, "This folder is not in a Git repository, so there is no change history to rank by.");
            throw new InvalidOperationException(GitDiagnosticSanitizer.Redact(discovery.Error.Trim()));
        }
        var root = System.IO.Path.GetFullPath(discovery.Output.TrimEnd('\r', '\n'));
        if (!await HasHeadAsync(root, cancellationToken)) return new(root, null, "The repository has no commits yet, so there is no change history to rank by.");
        return new(root, await ReadLogAsync(root, since, cancellationToken));
    }

    private static async Task<CodeMetricChangeHistory> ReadLogAsync(string root, DateTimeOffset? since, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            // -z writes file names as Git stores them, which is UTF-8.
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "--no-pager", "--no-optional-locks", "-c", "color.ui=false", "-c", "credential.interactive=never" }.Concat(CodeMetricGitLog.Arguments(since)))
            start.ArgumentList.Add(argument);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        foreach (var trace in new[] { "GIT_TRACE", "GIT_TRACE_CURL", "GIT_CURL_VERBOSE", "GIT_TRACE_PACKET", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF" })
            start.Environment[trace] = "0";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not start.");
        process.StandardInput.Close();
        var errorTask = ReadBoundedAsync(process.StandardError);
        try
        {
            var history = await CodeMetricGitLog.ReadAsync(process.StandardOutput, since, cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var error = await errorTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error.Text) ? $"Git exited with code {process.ExitCode}." : GitDiagnosticSanitizer.Redact(error.Text.Trim()));
            return history;
        }
        catch
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception kill) when (kill is InvalidOperationException or Win32Exception) { /* Exited meanwhile. */ }
            await process.WaitForExitAsync(CancellationToken.None);
            try
            {
                await errorTask.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
            }
            catch (TimeoutException)
            {
                errorTask.Forget();
            }
            throw;
        }
    }
}
