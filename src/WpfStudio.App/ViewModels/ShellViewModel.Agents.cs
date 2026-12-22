using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.ViewModels;

/// <summary>What the performance workbench and the tools offered to agents ask of the shell.</summary>
public sealed partial class ShellViewModel : IPerformanceHost, IAgentShell
{
    private readonly AgentServices _agents;
    public PerformanceProfilerViewModel PerformanceProfiler { get; }
    /// <summary>Settings › Agents: the MCP server, its token and what an agent may do.</summary>
    public McpSettingsViewModel Agents { get; }

    [RelayCommand]
    private Task OpenPerformanceTraceAsync() => GuardAsync(async () =>
    {
        ToolRequested?.Invoke(Workbenches.Performance);
        await PerformanceProfiler.InitializeAsync();
        await PerformanceProfiler.OpenTraceCommand.ExecuteAsync(null);
    });

    /// <summary>Opens the declaration of a method named as a trace names it, when the open solution declares it.</summary>
    async Task IPerformanceHost.GoToMethodAsync(string method)
    {
        var (type, member) = TraceFormat.Declaration(method);
        if (member.Length == 0)
        {
            Status = "This frame is not a method with source to open";
            return;
        }
        if (Workspace is null || !_workspace.IsConnected)
        {
            Status = "Open the solution this trace was recorded from to go to the source of a method";
            return;
        }
        await GuardAsync(async () =>
        {
            var results = await _workspace.SearchSymbolsAsync(new(member, 120), _lifetime.Token);
            var match = results.FirstOrDefault(result => result.Name == member && IsType(result.Container, type));
            if (match is null)
            {
                Status = $"{(type.Length == 0 ? member : type + "." + member)} is not declared in the open solution";
                return;
            }
            await NavigateAsync(match.Location.Path, match.Location.Line, match.Location.Column);
        });
    }

    // The container is a display name: Shop.Orders, or Shop.Cache<TKey, TValue> for a generic type.
    private static bool IsType(string? container, string type)
    {
        if (type.Length == 0) return true;
        if (container is null) return false;
        int generic = container.IndexOf('<');
        string name = generic < 0 ? container : container[..generic];
        return name.Equals(type, StringComparison.Ordinal) || name.EndsWith("." + type, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ IAgentShell
    WorkspaceSnapshot? IAgentShell.Workspace => Workspace;
    bool IAgentShell.IsSymbolSearchAvailable => _workspace.IsConnected;
    Task<IReadOnlyList<SymbolSearchResult>> IAgentShell.SearchSymbolsAsync(string query, int limit, CancellationToken token) => _workspace.SearchSymbolsAsync(new(query, limit), token);
    Task IAgentShell.ShowFileAsync(string path, int? line) => line is int number ? NavigateAsync(path, Math.Max(1, number), 1) : OpenDocumentAsync(path);

    async Task IAgentShell.ShowTraceAsync(StudioTraceFocus focus, CancellationToken token)
    {
        ToolRequested?.Invoke(Workbenches.Performance);
        int view = focus.View switch
        {
            StudioTraceView.FlameGraph => PerformanceProfilerViewModel.FlameView, StudioTraceView.CallTree => PerformanceProfilerViewModel.CallTreeView,
            StudioTraceView.HotSpots => PerformanceProfilerViewModel.HotSpotsView, StudioTraceView.Events => PerformanceProfilerViewModel.EventsView,
            _ => PerformanceProfilerViewModel.OverviewView,
        };
        if (focus.View == StudioTraceView.Timeline) PerformanceProfiler.ShowTimeline = true;
        await PerformanceProfiler.ShowAsync(focus.SessionId, view, focus.Method, focus.StartMs, focus.EndMs, token);
    }
}
