using System.Text.Json;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>What the adapter can do, and changing values while the program is paused.</summary>
public sealed partial class DebuggerViewModel
{
    private readonly List<JsonElement> capabilityChanges = [];
    private DebugRequests? requests;

    /// <summary>
    /// What the adapter of the current or last session said it can do, in its answer to <c>initialize</c> and any
    /// <c>capabilities</c> event since. Before the first session nothing is known, and nothing optional is offered.
    /// </summary>
    public DebugCapabilities AdapterCapabilities
    {
        get
        {
            var capabilities = DebugCapabilities.Read(session.Capabilities);
            foreach (var change in capabilityChanges) capabilities = capabilities.With(change);
            return capabilities;
        }
    }

    /// <summary>The optional requests, each sent only when <see cref="AdapterCapabilities"/> has it.</summary>
    private DebugRequests Requests => requests ??= new((command, arguments, cancellationToken) => session.RequestAsync(command, arguments, cancellationToken), () => AdapterCapabilities);

    private void StartCapabilities()
    {
        capabilityChanges.Clear();
        CapabilitiesChanged();
    }

    private void ApplyCapabilities(JsonElement change)
    {
        capabilityChanges.Add(change);
        CapabilitiesChanged();
    }

    /// <summary>Everything shown from the capabilities is read again: a new session's adapter may differ from the last.</summary>
    private void CapabilitiesChanged()
    {
        OnPropertyChanged(nameof(AdapterCapabilities));
        OnPropertyChanged(nameof(CanFilterExceptionTypes));
        OnPropertyChanged(nameof(ExceptionTypesToolTip));
        OnPropertyChanged(nameof(CanUseFunctionBreakpoints));
        OnPropertyChanged(nameof(FunctionBreakpointToolTip));
    }

    /// <summary>A variable inside a scope, object or collection, read at the stop <paramref name="version"/> and changed through <c>setVariable</c>.</summary>
    private DebugVariableViewModel Variable(DapVariable value, int container, int version)
    {
        var capabilities = AdapterCapabilities;
        return new(value.Name, value.Value, value.Type, value.VariablesReference, members => MembersReadAt(version, members))
        {
            Assign = capabilities.SetVariable ? text => AssignAsync(version, () => Requests.SetVariableAsync(container, value.Name, text)) : null,
            ReadOnlyReason = capabilities.SetVariable ? "" : DebugRequests.NoSetVariable,
            EvaluateName = value.EvaluateName, ReadAt = version
        };
    }

    /// <summary>A watch or Immediate window result, changed by assigning to its expression through <c>setExpression</c>.</summary>
    private DebugVariableViewModel Expression(string expression, string value, string? type, int reference, int frameId)
    {
        var capabilities = AdapterCapabilities;
        var version = stopVersion;
        return new(expression, value, type, reference, members => MembersReadAt(version, members))
        {
            Assign = capabilities.SetExpression ? text => AssignAsync(version, () => Requests.SetExpressionAsync(expression, text, frameId)) : null,
            ReadOnlyReason = capabilities.SetExpression ? "" : DebugRequests.NoSetExpression,
            EvaluateName = expression, ReadAt = version, FrameId = frameId
        };
    }

    /// <summary>
    /// Evaluates a hovered expression for a data tip that opens like a watch and can be changed like one; null when not
    /// paused, when the expression cannot be evaluated, or when the program moved on before the answer came.
    /// </summary>
    public async Task<DebugVariableViewModel?> EvaluateDataTipValueAsync(string expression, CancellationToken cancellationToken = default)
    {
        if (!IsStopped || SelectedFrame is not { } frame) return null;
        var version = stopVersion;
        try
        {
            var value = await client.EvaluateAsync(expression, frame.Id, "hover", cancellationToken);
            if (version != stopVersion || !IsStopped) return null;
            return Expression(expression, value.Result, value.Type.Length == 0 ? null : value.Type, value.VariablesReference, frame.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends an assignment, then reads again what it may have changed: the watches, and the values and open members of
    /// the locals. A value shown from an earlier stop is not the program's any more, so it is not sent.
    /// </summary>
    private async Task<string> AssignAsync(int version, Func<Task<DebugValue>> assign)
    {
        if (version != stopVersion || !IsStopped) throw new InvalidOperationException("The program has moved on since this value was read. Pause again to change it.");
        var result = await assign();
        if (version == stopVersion && IsStopped && SelectedFrame is { } frame) await GuardAsync(() => RefreshValuesAsync(frame));
        return result.Value;
    }

    /// <summary>Reads the frame's values again in place, so rows keep their places and open members stay open.</summary>
    private async Task RefreshValuesAsync(DebugFrame frame)
    {
        var version = stopVersion;
        var scopes = await client.GetScopesAsync(frame.Id);
        var fresh = new Dictionary<string, DapVariable>(StringComparer.Ordinal);
        foreach (var scope in scopes)
            foreach (var value in await client.GetVariablesAsync(scope.VariablesReference, 0, 200))
                fresh.TryAdd(value.Name, value);
        if (version != stopVersion || SelectedFrame?.Id != frame.Id || !IsStopped) return;
        foreach (var row in Locals)
            if (fresh.TryGetValue(row.Name, out var value)) row.Update(value.Value, value.VariablesReference);
        await RefreshWatchesAsync(frame.Id);
        RaiseValuesRefreshed();
    }
}
