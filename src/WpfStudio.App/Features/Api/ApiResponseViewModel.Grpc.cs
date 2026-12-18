using WpfStudio.Api.Grpc;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>A gRPC reply in the response panel: its status is the gRPC one, not the HTTP one it travelled in.</summary>
public sealed partial class ApiResponseViewModel
{
    private ApiResponseViewModel(GrpcReply reply) : this(reply.ToApiResponse(), null) => Grpc = reply;

    // A status without a reply yet: a stream arriving, or one cancelled.
    private static ApiResponseViewModel Placeholder(string status, string tone) => new((ApiResponse?)null, null) { GrpcStatusText = status, GrpcTone = tone };

    public static ApiResponseViewModel FromGrpc(GrpcReply reply) => new(reply);

    /// <summary>A server stream that is still arriving: its messages show in the Messages section.</summary>
    public static ApiResponseViewModel GrpcReceiving(GrpcMethod method) => Placeholder($"Receiving {method.Name}…", "Redirect");

    /// <summary>A server stream cancelled after some messages arrived: they stay in the Messages section.</summary>
    public static ApiResponseViewModel GrpcCancelled() => Placeholder("CANCELLED (1)", "ClientError");

    /// <summary>The gRPC reply this response came from, or null for an HTTP one.</summary>
    public GrpcReply? Grpc { get; }
    public bool IsGrpc => Grpc is not null || GrpcStatusText is not null;

    private string? GrpcStatusText
    {
        get => field ?? Grpc?.Status.Text;
        init;
    }

    // OK is success; a status the caller can act on (bad argument, not found, permission) is a client error; the rest are the server's.
    private string? GrpcTone
    {
        get => field ?? (Grpc?.Status.Code switch
        {
            null => null,
            0 => "Success",
            3 or 5 or 6 or 7 or 9 or 11 or 16 => "ClientError",
            1 => "Redirect",
            _ => "ServerError",
        });
        init;
    }
}
