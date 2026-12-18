using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.Features.Inspection;

/// <summary>An element the user clicked in the app for a UI test check: its node in the latest tree, or why there is none.</summary>
public sealed record UiTestRecordPick(string? NodeId, string Status);

/// <summary>What Record UI test… uses of live inspection: the connected session, and picking an element in the app.</summary>
public sealed partial class InspectionViewModel
{
    /// <summary>How long a pick for a check waits for a click in the app.</summary>
    public static readonly TimeSpan UiTestPickBudget = TimeSpan.FromMinutes(2);

    /// <summary>The session of the inspected app while it is connected, stopped in the debugger or not; null otherwise.</summary>
    internal IInspectionSession? UiTestRecordSession => !_disposed && _session is { IsConnected: true } session ? session : null;

    /// <summary>
    /// Starts Pick from app and waits for the element the user clicks there. Pressing Escape in the app, a pick outside the tree, the
    /// app going away or <paramref name="budget"/> running out ends it without an element; cancelling <paramref name="token"/> ends the
    /// pick in the app as well.
    /// </summary>
    internal async Task<UiTestRecordPick> PickForUiTestAsync(CancellationToken token, TimeSpan? budget = null)
    {
        var limit = budget ?? UiTestPickBudget;
        if (limit <= TimeSpan.Zero) return new(null, "No element was picked.");
        if (!IsConnected || IsPaused) return new(null, "No app is running with inspection. Start it with inspection, then add the check.");
        if (!CanPick()) return new(null, "This app's inspection agent cannot pick elements. Run it with inspection again.");
        var generation = _generation;
        var start = _selectedPickSequence;
        if (!IsPicking) await TogglePickingCommand.ExecuteAsync(null);
        if (!IsPicking) return new(null, PickStatus is { Length: > 0 } refused ? refused : "Picking could not start in the app.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(limit);
        try
        {
            while (true)
            {
                await Task.Delay(50, deadline.Token);
                if (generation != _generation || _disposed) return new(null, "The app disconnected before an element was picked.");
                if (_selectedPickSequence > start && SelectedNode is { } node) return new(node.Node.Id, "");
                if (!IsPicking && !_pickAwaitingSelection)
                    return new(null, PickStatus is { Length: > 0 } status && status != "Picking cancelled." ? status : "No element was picked.");
            }
        }
        catch (OperationCanceledException)
        {
            if (IsPicking && generation == _generation && !_disposed) await TogglePickingCommand.ExecuteAsync(null);
            return new(null, token.IsCancellationRequested ? "No element was picked." : "No element was picked in time. Add the check again when the app shows it.");
        }
    }
}
