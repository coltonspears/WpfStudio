using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <param name="OutputPath">The assembly the project builds, when the project model knows it. For an executable project, this is what trace_start's program takes.</param>
public sealed record StudioProject(string Name, string ProjectPath, string? TargetFramework, string? OutputPath, bool Executable);

/// <param name="Path">The solution, project or folder that is open, or null when nothing is.</param>
/// <param name="TraceFolder">Where recordings and exports are written.</param>
public sealed record StudioWorkspace(string StudioVersion, string? Path, IReadOnlyList<StudioProject> Projects, string TraceFolder, string? Note = null);

/// <param name="Line">1-based.</param>
public sealed record StudioSymbol(string Name, string Kind, string? Container, string Path, int Line);

public sealed record StudioSymbolList(IReadOnlyList<StudioSymbol> Symbols, string? Note = null);

/// <summary>The part of the performance workbench a request brings forward.</summary>
public enum StudioTraceView { Overview, Timeline, FlameGraph, CallTree, HotSpots, Events }

/// <param name="Method">Select this method in the view, by the name a trace tool printed.</param>
public sealed record StudioTraceFocus(string SessionId, StudioTraceView View, string? Method = null, double? StartMs = null, double? EndMs = null);

/// <summary>
/// What the IDE itself does for an agent. The application implements it over its shell; every member may be called
/// from any thread, and returns when the IDE has done what was asked.
/// </summary>
public interface IStudioHost
{
    Task<StudioWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken);
    /// <summary>Declarations in the open workspace whose name matches, best first.</summary>
    Task<IReadOnlyList<StudioSymbol>> FindSymbolsAsync(string query, int limit, CancellationToken cancellationToken);
    /// <exception cref="InvalidOperationException">The file cannot be opened; the message says why.</exception>
    Task OpenFileAsync(string path, int? line, CancellationToken cancellationToken);
    /// <exception cref="InvalidOperationException">The trace is not open.</exception>
    Task ShowTraceAsync(StudioTraceFocus focus, CancellationToken cancellationToken);
}

/// <summary>The IDE's own tools: what is open, where a symbol is declared, and showing the user a file or a trace.</summary>
public sealed class StudioToolProvider(IStudioHost host) : IMcpToolProvider
{
    public string Id => "studio";
    public string Title => "Workspace and editor";
    public string Summary => "See the open solution and its projects, find where a symbol is declared, and show the user a file or a trace in the IDE.";

    public string Instructions =>
        """
        The user is looking at WpfStudio while you work. Use studio_open_file and studio_show_trace to show them what you found, at the line or the view that matters, instead of only describing it.
        A method name from a trace (Namespace.Type.Method(args)) becomes a source location with studio_find_symbol: search for the method's simple name and match the container.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new StudioTools(host));
}

internal sealed class StudioTools(IStudioHost host)
{
    [McpServerTool(Name = "studio_get_workspace", Title = "Open workspace", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("What is open in the IDE: the solution or folder, and each project with its target framework and the assembly it builds. Use it to find the program to record with trace_start, or to learn which projects a file belongs to.")]
    public Task<StudioWorkspace> GetWorkspace(CancellationToken cancellationToken) => host.GetWorkspaceAsync(cancellationToken);

    [McpServerTool(Name = "studio_find_symbol", Title = "Find a declaration", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds types and members declared in the open workspace by name, and returns the file and line of each. Use it to get from a method named in a trace to its source. Search for the simple name (Checkout, not Shop.Orders.Checkout(int)); the container of each result tells overloads and namesakes apart.")]
    public async Task<StudioSymbolList> FindSymbol(
        [Description("A name or part of one, without namespace, parameters or generic arguments.")] string query,
        [Description("At most this many results, 1 to 100.")] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        query = query.Trim();
        if (query.Length == 0) throw new McpException("Give a name to search for.");
        if (query.Contains('(') || query.Contains(' ')) throw new McpException("Search for the simple name only: no parameters, no namespace. For 'Shop.Orders.Checkout(int)' search 'Checkout'.");
        var symbols = await host.FindSymbolsAsync(query, Math.Clamp(limit, 1, 100), cancellationToken).ConfigureAwait(false);
        return new(symbols, symbols.Count == 0 ? "Nothing in the open workspace is named like that. The method may belong to a package or the framework, or no solution is open; see studio_get_workspace." : null);
    }

    [McpServerTool(Name = "studio_open_file", Title = "Show a file in the editor", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Opens a file in the IDE's editor and brings it in front of the user, optionally at a line. It changes what the user is looking at, not the file. Use it to show the user the code you are talking about.")]
    public async Task<Done> OpenFile(
        [Description("Full path of a file on this machine.")] string path,
        [Description("1-based line to place the caret on.")] int? line = null,
        CancellationToken cancellationToken = default)
    {
        if (line is < 1) throw new McpException("line is 1-based.");
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new McpException($"There is no file at {full}.");
        await host.OpenFileAsync(full, line, cancellationToken).ConfigureAwait(false);
        return new(line is null ? $"{Path.GetFileName(full)} is open in the editor." : $"{Path.GetFileName(full)} is open in the editor at line {line}.");
    }

    [McpServerTool(Name = "studio_show_trace", Title = "Show a trace in the profiler", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Brings the IDE's performance profiler in front of the user on one open trace: a chosen view, optionally with a method selected and a time range zoomed. It changes what the user is looking at, nothing else. Use it to point the user at what you found, such as the flame graph with the slow method selected.")]
    public async Task<Done> ShowTrace(
        [Description("An open trace, from trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("overview (findings), timeline, flame_graph, call_tree, hot_spots or events.")] StudioTraceView view = StudioTraceView.Overview,
        [Description("Select this method: its name as a trace tool printed it, or part of it.")] string? method = null,
        [Description("Zoom to this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part.")] double? endMs = null,
        CancellationToken cancellationToken = default)
    {
        if ((startMs is null) != (endMs is null) || startMs < 0 || startMs >= endMs) throw new McpException("Give both startMs and endMs, with startMs before endMs, or neither.");
        await host.ShowTraceAsync(new(sessionId, view, string.IsNullOrWhiteSpace(method) ? null : method.Trim(), startMs, endMs), cancellationToken).ConfigureAwait(false);
        return new("The profiler is showing the trace.");
    }
}
