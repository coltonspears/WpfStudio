using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using WpfStudio.App.Features.Agents;
using WpfStudio.Bridge.Agents;
using WpfStudio.Contracts;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Gives the tools of extensions to coding agents.
/// </summary>
/// <param name="server">The server for agents. It asks this for its tools.</param>
/// <param name="ui">The UI thread.</param>
/// <param name="log">Where a failure to start the server again goes.</param>
internal sealed partial class StudioAgentTools(Lazy<McpServerController> server, IUiDispatcher ui, ILogger<StudioAgentTools> log) : IAgentTools, IMcpToolProvider
{
    // Keeps them apart from WpfStudio's own, and shows the user and the model where they come from.
    private const string Prefix = "ext_";

    // Extensions add their tools one after the other, and the server should start again only once.
    private static readonly TimeSpan s_rest = TimeSpan.FromMilliseconds(500);

    private readonly ConcurrentDictionary<string, AgentTool> _tools = new(StringComparer.Ordinal);
    private int _changes;

    /// <inheritdoc/>
    public string Id => "extensions";

    /// <inheritdoc/>
    public string Title => "Extensions";

    /// <inheritdoc/>
    public string Summary => _tools.IsEmpty
        ? "Tools that installed extensions add. None of them has any."
        : "Tools that installed extensions add.";

    /// <inheritdoc/>
    public string? Instructions => null;

    [GeneratedRegex("^[a-z0-9_]{1,60}$")]
    private static partial Regex ValidName { get; }

    /// <inheritdoc/>
    public IDisposable Add(AgentTool tool)
    {
        if (!ValidName.IsMatch(tool.Name))
        {
            throw new ArgumentException($"\"{tool.Name}\" can't be the name of a tool. Use up to 60 lower case letters, digits and underscores.", nameof(tool));
        }

        if (!_tools.TryAdd(tool.Name, tool))
        {
            throw new ArgumentException($"Another extension has a tool with the name \"{tool.Name}\" already.", nameof(tool));
        }

        ReloadSoon();

        return new OnDispose(() => Remove(tool));
    }

    /// <inheritdoc/>
    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) =>
    [
        .. _tools.Values
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .Select(ToServerTool)
    ];

    private static StudioMcpTool ToServerTool(AgentTool tool)
    {
        var made = McpServerTool.Create(tool.Method, new McpServerToolCreateOptions
        {
            Name = Prefix + tool.Name,
            Description = tool.Description,
            ReadOnly = tool.Access == AgentAccess.Read,
            SerializerOptions = StudioMcpTools.SerializerOptions
        });

        return new StudioMcpTool(made, tool.Access switch
        {
            AgentAccess.Read    => McpAccess.Read,
            AgentAccess.Control => McpAccess.Control,
            _                   => McpAccess.Build
        });
    }

    private void Remove(AgentTool tool)
    {
        _tools.TryRemove(tool.Name, out _);
        ReloadSoon();
    }

    private void ReloadSoon()
    {
        var change = Interlocked.Increment(ref _changes);
        ui.Post(() => ReloadAsync(change).Forget(error => LogReloadFailed(log, error)));
    }

    private async Task ReloadAsync(int change)
    {
        await Task.Delay(s_rest);
        if (change == Volatile.Read(ref _changes) && !server.Value.IsDisposed)
        {
            await server.Value.ReloadToolsAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server for coding agents could not take over the tools of extensions")]
    private static partial void LogReloadFailed(ILogger logger, Exception error);
}
