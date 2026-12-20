using System.Diagnostics;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>
/// gRPC calls through the same pooled handlers as HTTP requests, so a request's proxy, certificate setting and
/// sign-in apply to them exactly as they do to a send.
/// </summary>
public sealed partial class ApiSender
{
    /// <summary>The largest reply message accepted; 16 MB unless changed, as tests do.</summary>
    public int GrpcMessageLimit { get; set; } = GrpcTransport.DefaultMaxMessageBytes;

    /// <summary>
    /// Calls the request's gRPC method with its message, metadata (the headers and sign-in) and deadline, variables
    /// filled in. Each reply message is handed to <paramref name="onMessage"/> as it arrives, so a server stream can be
    /// shown while it lasts. A status other than OK is returned, not thrown.
    /// </summary>
    /// <exception cref="ApiRequestException">The request cannot be sent: no method chosen, a message that does not fit, or a connection that failed; the message says what to do.</exception>
    public async Task<GrpcReply> SendGrpcAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, GrpcProtoSet descriptors,
        Func<GrpcDecodedMessage, Task>? onMessage, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var settings = request.Grpc ?? new GrpcRequestSettings();
        if (settings.Service.Length == 0 || settings.Method.Length == 0) throw new ApiRequestException("Choose the service and the method to call.");
        var method = descriptors.FindMethod(settings.Service, settings.Method)
            ?? throw new ApiRequestException($"{settings.Service}/{settings.Method} is not in the loaded descriptors. Reload them, or choose another method.");
        if (!method.CanCall) throw new ApiRequestException(method.CannotCallReason);
        var variables = new VariableResolver(collection?.Variables, environment?.Variables);
        byte[] message;
        try
        {
            message = GrpcCodec.Encode(method.Input, variables.Resolve(request.Body), descriptors);
        }
        catch (GrpcCodecException exception)
        {
            throw new ApiRequestException("The message cannot be sent: " + exception.Message, exception);
        }

        var messages = new List<GrpcDecodedMessage>();
        var unknown = 0;
        var warnings = new List<string>();
        var (result, address, proxy) = await CallGrpcAsync(request, collection, environment, method.Path, message, !method.ServerStreaming, async bytes =>
        {
            GrpcDecodedMessage decoded;
            try
            {
                decoded = GrpcCodec.Decode(method.Output, bytes, descriptors);
            }
            catch (GrpcCodecException exception)
            {
                if (warnings.Count < 5) warnings.Add($"A reply message could not be read as {method.Output.FullName}: {exception.Message} Its bytes are shown in base64.");
                decoded = new GrpcDecodedMessage(new System.Text.Json.Nodes.JsonObject { ["@bytes"] = Convert.ToBase64String(bytes) }, 0);
            }
            unknown += decoded.UnknownFields;
            if (messages.Count < GrpcReply.MaxKeptMessages) messages.Add(decoded);
            if (onMessage is not null) await onMessage(decoded).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        if (unknown > 0) warnings.Add($"The reply had {GrpcReply.UnknownFieldsText(unknown)} that the descriptors do not describe; they are left out of the JSON. The server may be newer than its .proto files.");
        if (result.MessageCount > messages.Count) warnings.Add($"Only the first {messages.Count:N0} of {result.MessageCount:N0} messages were kept.");
        if (!method.ServerStreaming && result.Status.IsOk && result.MessageCount != 1) warnings.Add($"The server sent {result.MessageCount} messages for a unary call, which should have exactly one.");
        return new GrpcReply
        {
            Status = result.Status, Method = method, Headers = result.Headers, Trailers = result.Trailers, Messages = messages, MessageCount = result.MessageCount,
            UnknownFields = unknown, ElapsedMilliseconds = result.ElapsedMilliseconds, HeadersMilliseconds = result.HeadersMilliseconds, ReceivedBytes = result.ReceivedBytes,
            HttpStatus = result.HttpStatus, HttpVersion = result.HttpVersion, Address = address, Proxy = proxy, Warnings = warnings,
        };
    }

    /// <summary>Reads the server's services and message types through server reflection, with the request's address, metadata, proxy and certificate setting.</summary>
    /// <exception cref="GrpcDescriptorException">The server does not offer reflection or answered with an error.</exception>
    /// <exception cref="ApiRequestException">The server could not be reached.</exception>
    public Task<GrpcProtoSet> ReflectGrpcAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GrpcReflectionClient.LoadAsync(async (path, message, token) =>
        {
            var replies = new List<byte[]>();
            var (result, _, _) = await CallGrpcAsync(request, collection, environment, path, message, unary: true, bytes =>
            {
                replies.Add(bytes);
                return Task.CompletedTask;
            }, token).ConfigureAwait(false);
            return (result.Status, replies);
        }, cancellationToken);
    }

    /// <summary>The descriptors a gRPC request names: its .proto files, read off this thread, or the server's reflection.</summary>
    public Task<GrpcProtoSet> LoadGrpcDescriptorsAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        var settings = request.Grpc ?? new GrpcRequestSettings();
        if (settings.UseReflection) return ReflectGrpcAsync(request, collection, environment, cancellationToken);
        var files = settings.ProtoFiles.ToList();
        var folders = settings.ImportFolders.ToList();
        return Task.Run(() => GrpcProtoSet.Load(files, folders), cancellationToken);
    }

    /// <summary>
    /// A gRPC request sent the way an HTTP one is, for the collection runner and anything else that only knows
    /// <see cref="ApiResponse"/>: descriptors loaded, the call made, and the reply adapted.
    /// </summary>
    private async Task<ApiResponse> SendGrpcAsResponseAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken)
    {
        GrpcProtoSet descriptors;
        try
        {
            descriptors = await LoadGrpcDescriptorsAsync(request, collection, environment, cancellationToken).ConfigureAwait(false);
        }
        catch (GrpcDescriptorException exception)
        {
            throw new ApiRequestException(exception.Message, exception);
        }
        var reply = await SendGrpcAsync(request, collection, environment, descriptors, null, cancellationToken).ConfigureAwait(false);
        return reply.ToApiResponse();
    }

    private async Task<(GrpcTransportResult Result, Uri Address, string Proxy)> CallGrpcAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment,
        string methodPath, byte[] message, bool unary, Func<byte[], Task> onMessage, CancellationToken cancellationToken)
    {
        var proxy = ProxyFor(request, collection);
        if (proxy.Configuration.Validate() is { } proxyError) throw new ApiRequestException(proxyError + " (" + proxy.Source + ")");
        await OAuthClient.EnsureTokenAsync(this, request, collection, environment, _time, cancellationToken).ConfigureAwait(false);
        var snapshot = RequestSnapshot.Create(request, collection, environment);
        var address = snapshot.Address;
        if (address.Scheme is not ("http" or "https")) throw new ApiRequestException("A gRPC address starts with https:// (or http:// for a server without TLS), such as https://localhost:5001.");
        var seconds = request.Grpc?.DeadlineSeconds;
        var transport = new GrpcTransportRequest(address, methodPath, message)
        {
            Metadata = snapshot.AllHeaders(basicAsHeader: true, withContentType: false),
            Deadline = seconds is > 0 ? TimeSpan.FromSeconds(Math.Min(seconds.Value, 315_576_000)) : null,
            MaxMessageBytes = GrpcMessageLimit,
        };
        var lease = AcquireClient(new HandlerKey(proxy.Configuration, request.Settings.VerifyCertificates, false, request.Settings.UseCookies));
        try
        {
            // Without a deadline, a unary call waits as long as the request's timeout; a stream lasts until it ends or is cancelled.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var timed = unary && transport.Deadline is null && request.Settings.TimeoutSeconds > 0;
            if (timed) timeout.CancelAfter(TimeSpan.FromSeconds(request.Settings.TimeoutSeconds));
            try
            {
                return (await GrpcTransport.CallAsync(lease.Client, transport, onMessage, timeout.Token).ConfigureAwait(false), address, proxy.Describe());
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timed)
            {
                throw new ApiRequestException($"No reply within {request.Settings.TimeoutSeconds} seconds. Set a deadline, raise the timeout under Settings, or check the address and proxy ({proxy.Describe()}).");
            }
            catch (HttpRequestException exception)
            {
                throw new ApiRequestException(ExplainGrpc(exception, address, proxy), exception);
            }
            catch (ArgumentException exception)
            {
                throw new ApiRequestException(exception.Message, exception);
            }
        }
        finally
        {
            ReleaseClient(lease);
        }
    }

    private static string ExplainGrpc(HttpRequestException exception, Uri address, EffectiveProxy proxy)
    {
        var text = Explain(exception, address, proxy);
        // An http:// address is spoken to as HTTP/2 without TLS, which a server listening for HTTP/1.1 only, or a proxy, refuses.
        if (address.Scheme == "http" && exception.HttpRequestError is HttpRequestError.VersionNegotiationError or HttpRequestError.HttpProtocolError or HttpRequestError.ResponseEnded)
            text += " An http:// address is called with HTTP/2 without TLS: the server must accept that (in Kestrel, Protocols = Http2 on that endpoint), and it does not pass through a proxy. Use https:// otherwise.";
        Debug.Assert(text.Length > 0);
        return text;
    }
}
