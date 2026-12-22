using System.IO;
using System.Reflection;
using Microsoft.Extensions.Options;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Agents;

/// <summary>What the workspace tools need from the shell. Every member is called on the UI thread.</summary>
public interface IAgentShell
{
    WorkspaceSnapshot? Workspace { get; }
    bool IsSymbolSearchAvailable { get; }
    Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(string query, int limit, CancellationToken token);
    /// <summary>Opens the file in the editor, in front of everything else.</summary>
    Task ShowFileAsync(string path, int? line);
    /// <summary>Brings the performance workbench forward on one trace. Throws <see cref="InvalidOperationException"/> when it is not open.</summary>
    Task ShowTraceAsync(StudioTraceFocus focus, CancellationToken token);
}

/// <summary>
/// The IDE as the workspace tools see it. Tool calls arrive on server threads; each is carried to the UI thread, where
/// the shell lives, and answered when the shell has done what was asked.
/// </summary>
public sealed class StudioMcpHost(IUiDispatcher dispatcher, IOptions<StudioPaths> paths) : IStudioHost
{
    private IAgentShell? _shell;

    /// <summary>The shell calls this once it exists; until then the tools say the IDE is still starting.</summary>
    public void Attach(IAgentShell shell) => _shell = shell;
    private IAgentShell Shell => _shell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");
    /// <summary>The shell once it exists, for the other hosts the tools talk to.</summary>
    internal IAgentShell? AttachedShell => _shell;
    private string TraceFolder => Path.Combine(paths.Value.DataDirectory, "traces");
    private static string Version => typeof(StudioMcpHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "development build";

    public Task<StudioWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken) => OnUiAsync(() =>
    {
        var workspace = Shell.Workspace;
        if (workspace is null) return Task.FromResult(new StudioWorkspace(Version, null, [], TraceFolder, "No solution or folder is open in the IDE. Ask the user to open one, or work with running processes and trace files directly."));
        var projects = workspace.Projects.Select(project => new StudioProject(project.Name, project.ProjectPath, NullIfEmpty(project.TargetFramework), NullIfEmpty(project.OutputPath), project.IsExecutable)).ToArray();
        return Task.FromResult(new StudioWorkspace(Version, workspace.Path, projects, TraceFolder));
    }, cancellationToken);

    public Task<IReadOnlyList<StudioSymbol>> FindSymbolsAsync(string query, int limit, CancellationToken cancellationToken) => OnUiAsync<IReadOnlyList<StudioSymbol>>(async () =>
    {
        var shell = Shell;
        if (shell.Workspace is null) throw new InvalidOperationException("No solution is open in the IDE, so there are no declarations to search.");
        if (!shell.IsSymbolSearchAvailable) throw new InvalidOperationException("The IDE's language service is not running yet. Try again once the solution has finished loading.");
        var results = await shell.SearchSymbolsAsync(query, limit, cancellationToken);
        return [.. results.Take(limit).Select(result => new StudioSymbol(result.Name, result.Kind, NullIfEmpty(result.Container), result.Location.Path, result.Location.Line))];
    }, cancellationToken);

    public Task OpenFileAsync(string path, int? line, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.ShowFileAsync(path, line);
        return true;
    }, cancellationToken);

    public Task ShowTraceAsync(StudioTraceFocus focus, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.ShowTraceAsync(focus, cancellationToken);
        return true;
    }, cancellationToken);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Starts <paramref name="action"/> on the UI thread and waits for what it started, so an asynchronous shell operation is awaited to its end.</summary>
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = action();
            }
            catch (Exception ex)
            {
                started = Task.FromException<T>(ex);
            }
        }, token).ConfigureAwait(false);
        return await started!.ConfigureAwait(false);
    }
}
