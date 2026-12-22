using System.IO;
using System.Text;
using WpfStudio.Core.Agents;
using WpfStudio.Core.IO;
using WpfStudio.Mcp;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Agents;

/// <summary>A coding agent's program while the Agents pane runs it.</summary>
public interface IAgentProcess : IAsyncDisposable
{
    /// <summary>The pseudoconsole the pane's terminal shows. Null for a process without a screen, as in tests.</summary>
    ConPtySession? Terminal { get; }
    /// <summary>Completes with the exit code when the program has ended.</summary>
    Task<int> Exited { get; }
    /// <summary>Types text into the program as if from the keyboard.</summary>
    ValueTask WriteAsync(string text, CancellationToken cancellationToken = default);
    /// <summary>Ends the program and everything it started. Its output stays readable until the process is disposed.</summary>
    void Terminate();
}

/// <summary>Starts an agent's program. The pane only ever starts what <see cref="AgentCommandLine"/> built.</summary>
public interface IAgentProcessStarter
{
    /// <param name="observeOutput">Sees every chunk of output on the reading thread, before the terminal does.</param>
    Task<IAgentProcess> StartAsync(AgentLaunch launch, Action<byte[]> observeOutput, CancellationToken cancellationToken);
}

/// <summary>Runs an agent in a Windows pseudoconsole, the same one the Terminal pane uses.</summary>
public sealed class ConPtyAgentStarter : IAgentProcessStarter
{
    public async Task<IAgentProcess> StartAsync(AgentLaunch launch, Action<byte[]> observeOutput, CancellationToken cancellationToken)
    {
        // Output keeps flowing while the pane is hidden, so an agent working in the background is never held up by a terminal nobody shows.
        var options = new ConPtyOptions { Environment = launch.Environment, ObserveOutput = observeOutput, KeepOutputFlowing = true };
        var session = await Task.Run(() => new ConPtySession(launch.Executable, launch.Arguments, launch.WorkingDirectory, options), cancellationToken);
        return new Process(session);
    }

    private sealed class Process(ConPtySession session) : IAgentProcess
    {
        public ConPtySession? Terminal => session;
        public Task<int> Exited => session.Exited;
        public ValueTask WriteAsync(string text, CancellationToken cancellationToken = default) => session.WriteAsync(text, cancellationToken);
        public void Terminate() => session.Terminate();
        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}

/// <summary>
/// The file that tells Claude Code where WpfStudio's MCP server is, named on its command line. It lives in WpfStudio's data
/// folder, never in the repository, because it carries the token. Each WpfStudio process has its own, so another window
/// never changes or deletes it; it is rewritten when a session needs it and deleted when WpfStudio exits.
/// </summary>
public static class AgentConnectionFile
{
    public static string PathIn(string dataDirectory) => Path.Combine(dataDirectory, AgentConnectionFileName.For(Environment.ProcessId));

    /// <summary>Deletes the files that crashed or older WpfStudio processes left behind, which still hold a token. Best effort.</summary>
    public static void DeleteLeftovers(string dataDirectory)
    {
        string[] names;
        try
        {
            names = Directory.Exists(dataDirectory) ? [.. Directory.EnumerateFiles(dataDirectory, "agent-mcp*.json").Select(Path.GetFileName).OfType<string>()] : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var name in AgentConnectionFileName.Leftovers(names, Environment.ProcessId, IsWpfStudio)) Delete(Path.Combine(dataDirectory, name));
    }

    /// <summary>Whether a process with this number runs and is a WpfStudio, as the one that wrote the file was.</summary>
    private static bool IsWpfStudio(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            using var current = System.Diagnostics.Process.GetCurrentProcess();
            return !process.HasExited && string.Equals(process.ProcessName, current.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public static Task WriteAsync(string path, Uri endpoint, string token, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(McpClientSetup.McpServersJson(endpoint, token)), cancellationToken);

    /// <summary>Deletes the file if it is there. A file that cannot be deleted now is deleted at the next start.</summary>
    public static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
