using System.Globalization;

namespace WpfStudio.Api.Grpc;

/// <summary>The status codes a gRPC call ends with.</summary>
public enum GrpcStatusCode
{
    OK = 0, Cancelled = 1, Unknown = 2, InvalidArgument = 3, DeadlineExceeded = 4, NotFound = 5, AlreadyExists = 6, PermissionDenied = 7,
    ResourceExhausted = 8, FailedPrecondition = 9, Aborted = 10, OutOfRange = 11, Unimplemented = 12, Internal = 13, Unavailable = 14,
    DataLoss = 15, Unauthenticated = 16,
}

/// <summary>How a call ended: its code and the server's message, already percent-decoded.</summary>
public sealed record GrpcStatus(int Code, string Message)
{
    public GrpcStatus(GrpcStatusCode code, string message) : this((int)code, message) { }

    public bool IsOk => Code == 0;

    /// <summary>The name gRPC documents for the code, such as NOT_FOUND; the number alone for a code it does not define.</summary>
    public string Name => NameOf(Code);

    /// <summary>"NOT_FOUND (5)".</summary>
    public string Text => Name + " (" + Code.ToString(CultureInfo.InvariantCulture) + ")";

    public static string NameOf(int code) => code switch
    {
        0 => "OK", 1 => "CANCELLED", 2 => "UNKNOWN", 3 => "INVALID_ARGUMENT", 4 => "DEADLINE_EXCEEDED", 5 => "NOT_FOUND", 6 => "ALREADY_EXISTS",
        7 => "PERMISSION_DENIED", 8 => "RESOURCE_EXHAUSTED", 9 => "FAILED_PRECONDITION", 10 => "ABORTED", 11 => "OUT_OF_RANGE", 12 => "UNIMPLEMENTED",
        13 => "INTERNAL", 14 => "UNAVAILABLE", 15 => "DATA_LOSS", 16 => "UNAUTHENTICATED",
        _ => "CODE " + code.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The status gRPC prescribes when an HTTP status arrives without a gRPC one.</summary>
    public static GrpcStatusCode FromHttp(int httpStatus) => httpStatus switch
    {
        400 => GrpcStatusCode.Internal,
        401 => GrpcStatusCode.Unauthenticated,
        403 => GrpcStatusCode.PermissionDenied,
        404 => GrpcStatusCode.Unimplemented,
        429 or 502 or 503 or 504 => GrpcStatusCode.Unavailable,
        _ => GrpcStatusCode.Unknown,
    };

    /// <summary>A <c>grpc-message</c> value with its %XX escapes undone; an escape that is not valid stays as it is.</summary>
    public static string DecodeMessage(string? value) => string.IsNullOrEmpty(value) ? "" : Uri.UnescapeDataString(value);
}
