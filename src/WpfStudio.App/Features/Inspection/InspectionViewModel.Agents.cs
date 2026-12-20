using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Inspection;

/// <summary>
/// Live XAML as the WPF tools read it. The tools see what the pane holds: its latest tree, its binding issues and its
/// traces. They refresh it as the pane's own Refresh does, and read an element at the pane's tree revision, so that
/// neither invalidates what the user has selected or is editing. Every member runs on the UI thread and only reads.
/// </summary>
public sealed partial class InspectionViewModel
{
    private static readonly TimeSpan AgentRefreshWait = TimeSpan.FromSeconds(10);
    private bool _lastTreeTruncated;

    /// <summary>The connected application, or null when none is.</summary>
    internal WpfLiveApp? AppForAgent() => _session is { IsConnected: true, Hello: { } hello }
        ? new(hello.ProcessId, ".NET " + hello.RuntimeVersion, IsPaused, Status) : null;

    internal async Task<WpfLiveTree?> TreeForAgentAsync(bool refresh, CancellationToken token)
    {
        if (AppForAgent() is null) return null;
        if (refresh) await RefreshForAgentAsync(token);
        return AppForAgent() is { } app ? new(app, _lastNodes, _lastTreeTruncated, null) : null;
    }

    internal async Task<WpfLiveBindings?> BindingsForAgentAsync(bool refresh, CancellationToken token)
    {
        if (AppForAgent() is null) return null;
        if (refresh) await RefreshForAgentAsync(token);
        if (AppForAgent() is not { } app) return null;
        return new(app, [.. _issues.Issues.Select(issue => new WpfBindingIssue(issue.NodeId, issue.ElementLabel, issue.TargetProperty, issue.Path, issue.SourceType,
            issue.Category, issue.Explanation, issue.State, issue.Occurrences, issue.LastObserved))], [.. Traces], _scanIncomplete);
    }

    /// <exception cref="InvalidOperationException">The element is not in the latest tree, or the application cannot answer now.</exception>
    internal async Task<WpfLiveElement?> InspectForAgentAsync(string nodeId, CancellationToken token)
    {
        if (_session is not { IsConnected: true } session || AppForAgent() is not { } app) return null;
        if (IsPaused) throw new InvalidOperationException("The app is paused in the debugger, so its elements cannot be read. Continue it (debug_continue), then call again.");
        if (IsPropertyOperationRunning || IsSourceEditRunning) throw new InvalidOperationException("The user is changing a property in the Live XAML pane. Try again in a moment.");
        var generation = _generation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _poll?.Token ?? default);
        // The pane refreshes its tree every two seconds, and an element is read at a tree revision: one that moved on while
        // this read was on its way is read again, once, at the new revision.
        for (int attempt = 0; ; attempt++)
        {
            if (!_nodes.TryGetValue(nodeId, out var node))
                throw new InvalidOperationException($"No element '{nodeId}' is in the latest tree of the running app. It may have been removed; call live_visual_tree for the current ids.");
            long revision = _revision;
            var element = await session.InspectAsync(new(revision, nodeId), linked.Token);
            if (generation != _generation || !ReferenceEquals(_session, session)) return null;
            if (element.Available || attempt > 0 || revision == _revision) return new(app, node.Node, element);
        }
    }

    /// <summary>Reads a fresh tree as Refresh does, after one already under way has finished. A paused application keeps its last tree.</summary>
    private async Task RefreshForAgentAsync(CancellationToken token)
    {
        if (IsPaused) return;
        var startedAt = _time.GetTimestamp();
        while (_refreshing && _time.GetElapsedTime(startedAt) < AgentRefreshWait) await Task.Delay(TimeSpan.FromMilliseconds(50), _time, token);
        await RefreshAsync();
    }
}
