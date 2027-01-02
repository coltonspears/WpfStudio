using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests.Bridge;

/// <summary>
/// Previews and a running application from memory.
/// </summary>
internal sealed class FakeViews : IWpfHost
{
    private static readonly WpfLiveApp s_app = new(42, ".NET 10", Paused: false, "Connected");

    /// <summary>
    /// What was to be drawn last.
    /// </summary>
    public WpfRenderCall? Call { get; private set; }

    /// <summary>
    /// Whether an application runs.
    /// </summary>
    public bool IsRunning { get; set; } = true;

    public Task<WpfRender> RenderAsync(WpfRenderCall call, CancellationToken cancellationToken = default)
    {
        Call = call;
        var snapshot = new PreviewSnapshot(1, true, [9, 8], 300, 200, [], [new PreviewDiagnostic("A brush is missing.")]);

        return Task.FromResult(new WpfRender(snapshot, FromEditor: true, Unsaved: false, "Source preview", ["Empty list"]));
    }

    public Task<WpfLiveTree?> GetLiveTreeAsync(bool refresh, CancellationToken cancellationToken = default) => Task.FromResult(
        IsRunning
            ? new WpfLiveTree(s_app, [new InspectionNode("1", null, null, 1, "Shop.MainWindow", "Main", new InspectionBounds(0, 0, 800, 600), true)], Truncated: false, null)
            : null);

    public Task<WpfLiveElement?> InspectLiveAsync(string nodeId, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No such element.");

    public Task<WpfLiveBindings?> GetLiveBindingsAsync(bool refresh, CancellationToken cancellationToken = default) => Task.FromResult(
        IsRunning
            ? new WpfLiveBindings(
                s_app,
                [new WpfBindingIssue("1", "TextBlock #Total", "Text", "Sum", "Shop.Order", "MissingProperty", "Order has no property Sum.", "Active", 3, DateTimeOffset.Now)],
                [],
                ScanIncomplete: false)
            : null);
}
