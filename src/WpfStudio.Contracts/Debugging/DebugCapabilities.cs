using System.Text.Json;

namespace WpfStudio.Contracts.Debugging;

/// <summary>An exception filter an adapter offers, such as netcoredbg's <c>all</c> (every thrown exception) and <c>user-unhandled</c>.</summary>
public sealed record DebugExceptionFilter(string Filter, string Label);

/// <summary>
/// What a debug adapter said it can do, in its answer to <c>initialize</c>. A request is sent only when its capability
/// is here, so an adapter that says nothing is asked for nothing beyond what every adapter must answer.
/// </summary>
public sealed record DebugCapabilities
{
    /// <summary>No session has started yet, or the adapter answered <c>initialize</c> without a body.</summary>
    public static DebugCapabilities None { get; } = new();

    /// <summary>The filter ids the .NET adapters use for "when thrown" and "when not handled in your code".</summary>
    public const string ThrownFilter = "all", UserUnhandledFilter = "user-unhandled";

    /// <summary>False until an adapter has described itself.</summary>
    public bool IsKnown { get; init; }
    public bool SetVariable { get; init; }
    public bool SetExpression { get; init; }
    public bool FunctionBreakpoints { get; init; }
    public bool GotoTargets { get; init; }
    public bool ExceptionFilterOptions { get; init; }
    public bool ExceptionInfo { get; init; }
    public bool RestartRequest { get; init; }
    public bool StepInTargets { get; init; }
    public bool DataBreakpoints { get; init; }
    public bool TerminateThreads { get; init; }
    public IReadOnlyList<DebugExceptionFilter> ExceptionFilters { get; init; } = [];

    public bool HasExceptionFilter(string filter) => ExceptionFilters.Any(item => item.Filter == filter);

    /// <summary>Reads the body of the <c>initialize</c> response. A missing body, or one that is not an object, reads as <see cref="None"/>.</summary>
    public static DebugCapabilities Read(JsonElement body) => body.ValueKind == JsonValueKind.Object ? None.With(body) with { IsKnown = true } : None;

    /// <summary>
    /// Applies a <c>capabilities</c> event, which names only what changed. The event wraps them in <c>capabilities</c>;
    /// the bare object of an <c>initialize</c> body is read the same way.
    /// </summary>
    public DebugCapabilities With(JsonElement change)
    {
        if (DebugJson.Member(change, "capabilities") is { ValueKind: JsonValueKind.Object } wrapped) change = wrapped;
        if (change.ValueKind != JsonValueKind.Object) return this;
        return this with
        {
            IsKnown = true,
            SetVariable = Flag(change, "supportsSetVariable", SetVariable),
            SetExpression = Flag(change, "supportsSetExpression", SetExpression),
            FunctionBreakpoints = Flag(change, "supportsFunctionBreakpoints", FunctionBreakpoints),
            GotoTargets = Flag(change, "supportsGotoTargetsRequest", GotoTargets),
            ExceptionFilterOptions = Flag(change, "supportsExceptionFilterOptions", ExceptionFilterOptions),
            ExceptionInfo = Flag(change, "supportsExceptionInfoRequest", ExceptionInfo),
            RestartRequest = Flag(change, "supportsRestartRequest", RestartRequest),
            StepInTargets = Flag(change, "supportsStepInTargetsRequest", StepInTargets),
            DataBreakpoints = Flag(change, "supportsDataBreakpoints", DataBreakpoints),
            TerminateThreads = Flag(change, "supportsTerminateThreadsRequest", TerminateThreads),
            ExceptionFilters = DebugJson.Member(change, "exceptionBreakpointFilters") is { ValueKind: JsonValueKind.Array } filters
                ? [.. filters.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object && DebugJson.Text(item, "filter").Length > 0)
                    .Select(item => new DebugExceptionFilter(DebugJson.Text(item, "filter"), DebugJson.Text(item, "label")))]
                : ExceptionFilters
        };
    }

    // Only a JSON true turns a capability on: "true", 1 or an object is an adapter fault, and a request it then refused would end nothing but would confuse.
    private static bool Flag(JsonElement body, string name, bool current) => DebugJson.Member(body, name) is { } value ? value.ValueKind == JsonValueKind.True : current;
}

/// <summary>Reads adapter JSON the way the debugger pane does: an absent or mistyped field is empty, never an exception.</summary>
internal static class DebugJson
{
    public static JsonElement? Member(JsonElement value, string property) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var member) ? member : null;
    public static string Text(JsonElement value, string property) => OptionalText(value, property) ?? "";
    public static string? OptionalText(JsonElement value, string property) => Member(value, property) is { ValueKind: not JsonValueKind.Null } member ? member.ToString() : null;
    public static int Int(JsonElement value, string property) => Member(value, property) is { } member ? AsInt(member) ?? 0 : 0;
    public static int? AsInt(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    public static IEnumerable<JsonElement> Objects(JsonElement body, string property) =>
        Member(body, property) is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object) : [];
}
