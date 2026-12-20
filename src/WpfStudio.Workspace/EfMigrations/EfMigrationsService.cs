using System.Diagnostics;
using System.Text;

namespace WpfStudio.Workspace.EfMigrations;

/// <summary>How one command ended: its exit code, whether Cancel stopped it, and what it printed on both streams, in order.</summary>
public sealed record EfMigrationsRun(int ExitCode, bool Cancelled, string Output)
{
    public bool Succeeded => ExitCode == 0 && !Cancelled;
}

/// <summary>Runs the window's <c>dotnet</c> commands; tests put a fake in its place, so no test runs the real tool.</summary>
public interface IEfMigrationsRunner
{
    /// <summary>
    /// Runs <paramref name="command"/>, handing each line of its output to <paramref name="line"/> as it comes (on a pool thread).
    /// Cancelling ends the process and its children and returns a cancelled run with what it printed until then.
    /// </summary>
    Task<EfMigrationsRun> RunAsync(EfMigrationsCommand command, Action<string>? line, CancellationToken cancellationToken);
}

/// <summary>
/// Starts <c>dotnet</c> the way the build, publish and test runners do (<see cref="ProcessRunner"/>: no inherited MSBuild paths,
/// no logo or telemetry), drains both streams line by line, and keeps the text so the JSON and the errors can be read from it.
/// </summary>
public sealed class EfMigrationsService : IEfMigrationsRunner
{
    /// <summary>Kept of the output for reading, at least; a long build log before the JSON loses its start, never its end.</summary>
    internal const int KeptCharacters = 4 * 1024 * 1024;

    public async Task<EfMigrationsRun> RunAsync(EfMigrationsCommand command, Action<string>? line, CancellationToken cancellationToken)
    {
        var start = ProcessRunner.DotNet(command.WorkingDirectory, [.. command.Arguments]);
        // The window recognises the CLI's and the tool's messages (a missing tool, a failed build) by their English text.
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        cancellationToken.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Could not start dotnet.");
        var text = new StringBuilder();
        var gate = new object();
        void Report(string value)
        {
            lock (gate)
            {
                text.Append(value).Append('\n');
                // Trimmed in large steps, so a long log is not copied again for every line.
                if (text.Length > 2 * KeptCharacters) text.Remove(0, text.Length - KeptCharacters);
            }
            line?.Invoke(value);
        }
        string Text()
        {
            lock (gate) return text.ToString();
        }
        using var registration = cancellationToken.Register(() => ProcessRunner.Kill(process));
        async Task PumpAsync(StreamReader reader)
        {
            // Killing the process ends these streams; cancelling the read instead would lose the last lines.
            await foreach (var value in BoundedLineReader.ReadLinesAsync(reader, CancellationToken.None).ConfigureAwait(false)) Report(value);
        }
        var stdout = PumpAsync(process.StandardOutput);
        var stderr = PumpAsync(process.StandardError);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return new EfMigrationsRun(process.ExitCode, false, Text());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ProcessRunner.Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return new EfMigrationsRun(-1, true, Text());
        }
    }
}
