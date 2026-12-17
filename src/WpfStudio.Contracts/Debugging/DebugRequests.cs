using System.Text.Json;

namespace WpfStudio.Contracts.Debugging;

/// <summary>Sends one request to the adapter and returns the body of its answer; a refused request throws with the adapter's message.</summary>
public delegate Task<JsonElement> DebugRequestSender(string command, object? arguments, CancellationToken cancellationToken);

/// <summary>The adapter in use never said it can do this, so nothing was sent. The message is written for the person debugging.</summary>
public sealed class DebugCapabilityException(string message) : NotSupportedException(message);

/// <summary>A value as the adapter prints it, after an evaluation or an assignment.</summary>
public sealed record DebugValue(string Value, string Type, int VariablesReference);
/// <summary>A breakpoint on every method with this name. netcoredbg matches the trailing parts: <c>Save</c>, <c>Order.Save</c> or <c>Shop.Order.Save</c>.</summary>
public sealed record FunctionBreakpoint(string Name, string? Condition = null, bool Enabled = true);
public sealed record FunctionBreakpointAnswer(int? Id, bool Verified, string? Message);
/// <summary>A place execution can be moved to, as the adapter offers it for a source line.</summary>
public sealed record GotoTarget(int Id, string Label, int Line);

/// <summary>
/// The requests that only some adapters answer: changing a value, function breakpoints, exception filters, moving the
/// next statement. Each one checks what the adapter advertised first and throws <see cref="DebugCapabilityException"/>
/// without sending anything when it did not.
/// </summary>
public sealed class DebugRequests(DebugRequestSender send, Func<DebugCapabilities> capabilities)
{
    public const string NoSetVariable = "The debugger in use cannot change the value of a variable.";
    public const string NoSetExpression = "The debugger in use cannot assign to an expression.";
    public const string NoFunctionBreakpoints = "The debugger in use does not support breaking at a function by name.";
    public const string NoGoto = "The debugger in use cannot move the next statement.";

    /// <summary>Changes a variable inside its container: a scope, an object or a collection.</summary>
    public async Task<DebugValue> SetVariableAsync(int variablesReference, string name, string value, CancellationToken cancellationToken = default)
    {
        if (!capabilities().SetVariable) throw new DebugCapabilityException(NoSetVariable);
        return Value(await send("setVariable", new { variablesReference, name, value }, cancellationToken).ConfigureAwait(false), "value");
    }

    /// <summary>Assigns to an expression in a frame, which is how a watch or an Immediate window assignment changes a value.</summary>
    public async Task<DebugValue> SetExpressionAsync(string expression, string value, int frameId, CancellationToken cancellationToken = default)
    {
        if (!capabilities().SetExpression) throw new DebugCapabilityException(NoSetExpression);
        return Value(await send("setExpression", new { expression, value, frameId }, cancellationToken).ConfigureAwait(false), "value");
    }

    /// <summary>Evaluates in a frame. Every adapter answers this; <paramref name="context"/> is <c>repl</c> for the Immediate window.</summary>
    public async Task<DebugValue> EvaluateAsync(string expression, int frameId, string context, CancellationToken cancellationToken = default) =>
        Value(await send("evaluate", new { expression, frameId, context }, cancellationToken).ConfigureAwait(false), "result");

    /// <summary>Replaces every function breakpoint with the enabled ones given. The answers come back in the same order.</summary>
    public async Task<IReadOnlyList<FunctionBreakpointAnswer>> SetFunctionBreakpointsAsync(IEnumerable<FunctionBreakpoint> breakpoints, CancellationToken cancellationToken = default)
    {
        if (!capabilities().FunctionBreakpoints) throw new DebugCapabilityException(NoFunctionBreakpoints);
        var items = breakpoints.Where(item => item.Enabled).Select(item =>
        {
            var entry = new Dictionary<string, string> { ["name"] = item.Name };
            if (!string.IsNullOrWhiteSpace(item.Condition)) entry["condition"] = item.Condition;
            return entry;
        }).ToArray();
        var body = await send("setFunctionBreakpoints", new { breakpoints = items }, cancellationToken).ConfigureAwait(false);
        // By position, so an entry that cannot be read still keeps its place.
        return DebugJson.Member(body, "breakpoints") is { ValueKind: JsonValueKind.Array } answers
            ? [.. answers.EnumerateArray().Select(item => new FunctionBreakpointAnswer(DebugJson.Member(item, "id") is { } id ? DebugJson.AsInt(id) : null,
                DebugJson.Member(item, "verified")?.ValueKind == JsonValueKind.True, DebugJson.OptionalText(item, "message")))]
            : [];
    }

    /// <summary>
    /// Tells the adapter which exceptions stop the program, and returns what it could not be asked for. <c>filterOptions</c>
    /// is left out when there are none: an adapter that never advertised them then gets the request it always got.
    /// </summary>
    public async Task<ExceptionBreakRequest> SetExceptionBreakpointsAsync(ExceptionBreakSettings settings, CancellationToken cancellationToken = default)
    {
        var request = settings.ToRequest(capabilities());
        var arguments = new Dictionary<string, object> { ["filters"] = request.Filters };
        // netcoredbg reads each entry as a map of strings, so an entry carries these two strings and nothing else.
        if (request.FilterOptions.Count > 0) arguments["filterOptions"] = request.FilterOptions.Select(option => new { filterId = option.FilterId, condition = option.Condition }).ToArray();
        await send("setExceptionBreakpoints", arguments, cancellationToken).ConfigureAwait(false);
        return request;
    }

    /// <summary>Where on a line execution could be moved to; empty when the line has no such place.</summary>
    public async Task<IReadOnlyList<GotoTarget>> GotoTargetsAsync(string path, int line, CancellationToken cancellationToken = default)
    {
        if (!capabilities().GotoTargets) throw new DebugCapabilityException(NoGoto);
        var body = await send("gotoTargets", new { source = new { path }, line }, cancellationToken).ConfigureAwait(false);
        return [.. DebugJson.Objects(body, "targets").Where(item => DebugJson.Member(item, "id") is { } id && DebugJson.AsInt(id) is not null)
            .Select(item => new GotoTarget(DebugJson.Int(item, "id"), DebugJson.Text(item, "label"), DebugJson.Int(item, "line")))];
    }

    /// <summary>Moves a thread's next statement to a target from <see cref="GotoTargetsAsync"/>. The adapter then reports a stop there.</summary>
    public async Task GotoAsync(int threadId, int targetId, CancellationToken cancellationToken = default)
    {
        if (!capabilities().GotoTargets) throw new DebugCapabilityException(NoGoto);
        await send("goto", new { threadId, targetId }, cancellationToken).ConfigureAwait(false);
    }

    private static DebugValue Value(JsonElement body, string property) => new(DebugJson.Text(body, property), DebugJson.Text(body, "type"), DebugJson.Int(body, "variablesReference"));
}
