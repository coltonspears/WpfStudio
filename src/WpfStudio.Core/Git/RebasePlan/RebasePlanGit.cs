using System.Diagnostics;
using System.Text;

namespace WpfStudio.Core.Git.RebasePlan;

/// <summary>What one git command printed and how it ended.</summary>
public sealed record RebasePlanGitResult(int ExitCode, string Output, string Error)
{
    public string Display => (Output.TrimEnd() + (Output.Trim().Length > 0 && Error.Trim().Length > 0 ? "\n" : "") + Error.TrimEnd()).Trim();

    public RebasePlanGitResult EnsureSuccess() =>
        ExitCode == 0 ? this : throw new InvalidOperationException(Display.Length == 0 ? $"Git exited with code {ExitCode}." : Display);
}

/// <summary>
/// Runs git for the rebase planner without a shell, a terminal, a pager or an editor. Every command gets
/// <c>GIT_TERMINAL_PROMPT=0</c> and the editor <c>:</c> (Git's own "keep the message" editor, which never starts a program), so
/// nothing waits for input; cancelling kills the process. Output is read as UTF-8, which Git uses for messages and paths
/// (<c>core.quotepath=false</c>).
/// </summary>
public static class RebasePlanGit
{
    private const int OutputLimit = 16 * 1024 * 1024;

    /// <summary>The git program; a test may point it elsewhere.</summary>
    public static string Program { get; set; } = "git";

    public static async Task<RebasePlanGitResult> RunAsync(string directory, IEnumerable<string> arguments, CancellationToken cancellationToken,
        bool allowFailure = false, IReadOnlyDictionary<string, string>? environment = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Program)
        {
            WorkingDirectory = directory, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "--no-pager", "-c", "core.quotepath=false", "-c", "color.ui=false", "-c", "credential.interactive=never", "-c", "advice.waitingForEditor=false" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        start.Environment["GIT_EDITOR"] = ":";
        start.Environment["GIT_SEQUENCE_EDITOR"] = ":";
        // A repository is always named by the working directory, never by variables a parent process (a hook, a terminal) left behind.
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_PREFIX", "GIT_REFLOG_ACTION" }) start.Environment.Remove(name);
        foreach (var trace in new[] { "GIT_TRACE", "GIT_TRACE_CURL", "GIT_CURL_VERBOSE", "GIT_TRACE_PACKET", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF" })
            start.Environment[trace] = "0";
        if (environment is not null) foreach (var (name, value) in environment) start.Environment[name] = value;

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not start.");
        var outputTask = ReadBoundedAsync(process.StandardOutput);
        var errorTask = ReadBoundedAsync(process.StandardError);
        try
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception kill) when (kill is InvalidOperationException or System.ComponentModel.Win32Exception) { /* It exited meanwhile. */ }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            // A hook's children may hold the pipes after git is gone; cancelling does not wait for them.
            try
            {
                await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException) { /* The readers finish when those children exit. */ }
            throw;
        }
        var output = await outputTask.ConfigureAwait(false);
        var error = await errorTask.ConfigureAwait(false);
        var result = new RebasePlanGitResult(process.ExitCode, output, error);
        return allowFailure ? result : result.EnsureSuccess();
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        var builder = new StringBuilder();
        var buffer = new char[8192];
        int count;
        while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            if (builder.Length < OutputLimit) builder.Append(buffer, 0, Math.Min(count, OutputLimit - builder.Length));
        return builder.ToString();
    }
}
