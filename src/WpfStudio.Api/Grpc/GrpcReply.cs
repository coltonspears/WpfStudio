using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Grpc;

/// <summary>What a gRPC call returned: its status, headers and trailers, and the reply messages as JSON.</summary>
public sealed class GrpcReply
{
    /// <summary>The most messages of a server stream that are kept; later ones are counted but not kept.</summary>
    public const int MaxKeptMessages = 2000;

    public required GrpcStatus Status { get; init; }
    public required GrpcMethod Method { get; init; }
    public IReadOnlyList<KeyValue> Headers { get; init; } = [];
    public IReadOnlyList<KeyValue> Trailers { get; init; } = [];
    public IReadOnlyList<GrpcDecodedMessage> Messages { get; init; } = [];
    /// <summary>Every message received, kept or not.</summary>
    public int MessageCount { get; init; }
    /// <summary>Fields in the reply that the descriptors do not describe: left out of the JSON, but counted.</summary>
    public int UnknownFields { get; init; }
    public long ElapsedMilliseconds { get; init; }
    public long HeadersMilliseconds { get; init; }
    public long ReceivedBytes { get; init; }
    public int HttpStatus { get; init; }
    public string HttpVersion { get; init; } = "";
    public Uri? Address { get; init; }
    public string Proxy { get; init; } = "";
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>The reply as JSON: the one message of a unary call, or an array of a stream's messages.</summary>
    public string Text => Method.ServerStreaming
        ? GrpcCodec.Format(new JsonArray(Messages.Select(message => message.Json?.DeepClone()).ToArray()))
        : Messages.Count > 0 ? Messages[0].Text : "";

    /// <summary>
    /// The reply in the shape the response panel, the response history and the request's tests read: the JSON as the
    /// body, headers then trailers (a <c>grpc-status</c> trailer is always there to test), and the status message and
    /// unknown fields as warnings. Its HTTP status is the transport's, normally 200.
    /// </summary>
    public ApiResponse ToApiResponse()
    {
        var text = Text;
        var headers = Headers.Select(header => new KeyValue(header.Key, header.Value) { Description = "header" })
            .Concat(Trailers.Select(trailer => new KeyValue(trailer.Key, trailer.Value) { Description = "trailer" })).ToList();
        if (!headers.Exists(header => header.Key.Equals("grpc-status", StringComparison.OrdinalIgnoreCase)))
            headers.Add(new KeyValue("grpc-status", Status.Code.ToString(CultureInfo.InvariantCulture)) { Description = "decided by WpfStudio: " + Status.Name });
        var warnings = new List<string>();
        if (!Status.IsOk) warnings.Add(Status.Text + (Status.Message.Length > 0 ? ": " + Status.Message : ""));
        warnings.AddRange(Warnings);
        var body = Encoding.UTF8.GetBytes(text);
        return new ApiResponse
        {
            StatusCode = HttpStatus,
            ReasonPhrase = Status.Text,
            HttpVersion = HttpVersion,
            Headers = headers,
            Body = body,
            ElapsedMilliseconds = ElapsedMilliseconds,
            HeadersMilliseconds = HeadersMilliseconds,
            MediaType = "application/json",
            Text = text,
            Pretty = text,
            IsJson = text.Length > 0,
            Address = Address,
            Proxy = Proxy,
            Warnings = warnings,
        };
    }

    public static string UnknownFieldsText(int count) => count == 1 ? "1 unknown field" : count.ToString(CultureInfo.InvariantCulture) + " unknown fields";
}
