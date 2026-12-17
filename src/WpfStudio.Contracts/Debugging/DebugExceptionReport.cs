using System.Text.Json;

namespace WpfStudio.Contracts.Debugging;

/// <summary>One exception of a chain: the one the program stopped on, or one of its inner exceptions.</summary>
public sealed record DebugExceptionDetail(string Type, string Message, string StackTrace, string Source)
{
    /// <summary>The type and message on one line, as a log would print them.</summary>
    public string Headline => Message.Length == 0 ? Type : Type + ": " + Message;
}

/// <summary>
/// What the adapter says about the exception a thread stopped on, read from its answer to <c>exceptionInfo</c>.
/// <see cref="Chain"/> starts with the exception itself and goes inward; it is empty when the adapter sent no details.
/// </summary>
/// <param name="BreakMode"><c>always</c> (thrown), <c>userUnhandled</c> or <c>unhandled</c>, as the protocol names them; empty when unknown.</param>
public sealed record DebugExceptionReport(string ExceptionId, string Description, string BreakMode, IReadOnlyList<DebugExceptionDetail> Chain)
{
    private const int DeepestInner = 32;

    public static DebugExceptionReport Read(JsonElement body)
    {
        var chain = new List<DebugExceptionDetail>();
        var details = DebugJson.Member(body, "details");
        while (details is { ValueKind: JsonValueKind.Object } current && chain.Count < DeepestInner)
        {
            var type = DebugJson.Text(current, "fullTypeName") is { Length: > 0 } full ? full : DebugJson.Text(current, "typeName");
            chain.Add(new(type, DebugJson.Text(current, "message"), DebugJson.Text(current, "stackTrace"), DebugJson.Text(current, "source")));
            // The protocol allows several inner exceptions; a .NET exception has one, and AggregateException's others are reached by expanding $exception.
            details = DebugJson.Member(current, "innerException") is { ValueKind: JsonValueKind.Array } inner ? inner.EnumerateArray().FirstOrDefault() : null;
        }
        return new(DebugJson.Text(body, "exceptionId"), DebugJson.Text(body, "description"), DebugJson.Text(body, "breakMode"), chain);
    }

    /// <summary>The exception's full type name. netcoredbg prefixes its id with the category, as in <c>CLR/System.InvalidOperationException</c>.</summary>
    public string Type => Chain.Count > 0 && Chain[0].Type.Length > 0 ? Chain[0].Type : ExceptionId[(ExceptionId.IndexOf('/') + 1)..];
    public string Message => Chain.Count > 0 ? Chain[0].Message : "";
    public IReadOnlyList<DebugExceptionDetail> InnerExceptions => Chain.Count > 1 ? [.. Chain.Skip(1)] : [];
    public string StackTrace => Chain.Count > 0 ? Chain[0].StackTrace : "";

    /// <summary>Why the program stopped on it, in plain words; empty when the adapter did not say.</summary>
    public string Reason => BreakMode switch
    {
        "always" => "Stopped where it was thrown",
        "userUnhandled" => "Not handled in your code",
        "unhandled" => "Not handled anywhere: the program ends if it continues",
        _ => ""
    };
}
