#if !NETFRAMEWORK
using System.Text.Json;
#endif

namespace WpfStudio.Inspection.Protocol;

public static class InspectionProtocol
{
    public const int Version = 1;
    // A whole-window tree of 20,000 elements is several megabytes of JSON.
    public const int MaximumFrameBytes = 64 * 1024 * 1024;
    public const string PipeVariable = "WPFSTUDIO_INSPECTION_PIPE";
    public const string TokenVariable = "WPFSTUDIO_INSPECTION_TOKEN";
    public const string OwnerVariable = "WPFSTUDIO_INSPECTION_OWNER_PID";
    /// <summary>
    /// Milliseconds one appearance capture may hold a dispatcher of the inspected application. Left unset, users get
    /// ResourceStyleReader's default; tests that check what a capture finds, rather than how fast, set it higher.
    /// </summary>
    public const string CaptureBudgetVariable = "WPFSTUDIO_INSPECTION_CAPTURE_BUDGET_MS";
#if !NETFRAMEWORK
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);
#endif
}

// The live-inspection wire format is not part of the .NET Framework preview host.
#if !NETFRAMEWORK
public sealed record InspectionMessage(string Kind, long Id, JsonElement Payload, string? Error = null)
{
    public static InspectionMessage Create<T>(string kind, long id, T payload, string? error = null) =>
        new(kind, id, JsonSerializer.SerializeToElement(payload, InspectionProtocol.JsonOptions), error);

    public T GetPayload<T>() => Payload.Deserialize<T>(InspectionProtocol.JsonOptions)
        ?? throw new InvalidDataException("The inspection message has no payload.");
}
#endif

public sealed record InspectionHello(int ProtocolVersion, string Token, int ProcessId, string RuntimeVersion,
    string AgentVersion, IReadOnlyList<string> Capabilities);
public sealed record InspectionWelcome(int ProtocolVersion, string SessionId);
public sealed record InspectionTreeRequest(int MaximumNodes = InspectionTreeRequest.DefaultMaximumNodes)
{
    /// <summary>The IDE's tree virtualizes, so this bounds the walk in the inspected application rather than the view.</summary>
    public const int DefaultMaximumNodes = 20_000;
}
public sealed record InspectionNodeRequest(long Revision, string NodeId);
public sealed record InspectionBounds(double X, double Y, double Width, double Height);
// A BAML/source location is only a hint. It is not a verified current-buffer edit target.
public sealed record InspectionSourceHint(string Uri, int Line, int Column);
public sealed record InspectionNode(string Id, string? ParentId, string? LogicalParentId, int DispatcherId,
    string Type, string? Name, InspectionBounds? Bounds, bool IsVisual, string? WindowTitle = null,
    InspectionSourceHint? Source = null);
public sealed record InspectionTrace(long Id, DateTimeOffset Timestamp, string Message, int Count);
public sealed record InspectionTree(long Revision, IReadOnlyList<InspectionNode> Nodes,
    IReadOnlyList<InspectionTrace> Traces, bool Truncated = false, string? Status = null,
    IReadOnlyList<InspectionBindingObservation>? BindingObservations = null,
    IReadOnlyList<string>? ScannedBindingNodes = null, bool BindingScanTruncated = false,
    InspectionPickState? Pick = null);
public sealed record InspectionBinding(string? Path, string Status, string Category, string Explanation,
    string? SourceType = null, string? ResolvedSourceType = null, string? ResolvedProperty = null,
    bool HasValidationError = false, InspectionBindingDetails? Details = null, BindingSourcesSnapshot? Sources = null);
/// <summary><paramref name="StandardValues"/> are the names of the property's enumeration, for the editor to offer; null for any other type, and from an agent that does not report them.</summary>
public sealed record InspectionProperty(string Name, string OwnerType, string OwnerAssembly, string Type,
    string Value, string ValueSource, bool IsExpression, bool IsAnimated, bool IsCoerced,
    InspectionBinding? Binding = null, string? PropertyId = null, string? EditToken = null,
    bool CanEdit = false, string? EditableValue = null, bool IsNull = false,
    bool IsOverridden = false, string? EditUnavailableReason = null,
    string? SourceEditToken = null, bool CanWriteSource = false, string? SourceUnavailableReason = null,
    IReadOnlyList<string>? StandardValues = null);
public sealed record InspectionElement(long Revision, string NodeId, IReadOnlyList<InspectionProperty> Properties,
    string? DataContextType, bool Available, string? Status = null, LayoutSnapshot? Layout = null);
public sealed record InspectionBindingObservation(string BindingId, string NodeId, string TargetProperty,
    string OwnerType, string OwnerAssembly, InspectionBinding Binding);
