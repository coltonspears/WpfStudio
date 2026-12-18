using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

public sealed partial class ApiClientViewModel
{
    /// <summary>
    /// The descriptors a tab's gRPC request names: its .proto files, read off this thread, or the server's reflection
    /// with the request's address, metadata, proxy and the active environment.
    /// </summary>
    internal async Task<GrpcProtoSet> LoadGrpcDescriptorsAsync(ApiRequestTabViewModel tab, CancellationToken cancellationToken)
    {
        var request = tab.ToModel();
        var collection = FindCollection(tab.CollectionId);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        // Reflection signs in like a send does, so the sender gets a copy of the collection it may renew a token on.
        return await Sender.LoadGrpcDescriptorsAsync(request, collection is null ? null : ApiJson.Clone(collection), CurrentEnvironment, linked.Token);
    }

    internal Task<string?> PickProtoFileAsync() => _files.OpenFileAsync("Choose a .proto file that describes the service", "Protocol Buffers (*.proto)|*.proto|All files (*.*)|*.*", WorkspaceDirectory);

    internal Task<string?> PickFolderAsync(string title, string? start) => _files.OpenFolderAsync(title, start ?? WorkspaceDirectory);

    /// <summary>
    /// Calls the tab's gRPC method and shows the reply: a server stream's messages as they arrive, then the status,
    /// headers, trailers and JSON in the response panel, with the request's tests and captures run on it.
    /// </summary>
    private async Task SendGrpcAsync(ApiRequestTabViewModel tab, ApiRequest request, ApiCollection? collection, ApiCollection? sent, ApiEnvironment? environment,
        OAuthToken? requestToken, OAuthToken? collectionToken, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var grpc = tab.Grpc;
        var streaming = false;
        GrpcReply? reply = null;
        Status = $"Calling {request.Grpc?.Service}/{request.Grpc?.Method}…";
        try
        {
            var descriptors = await grpc.DescriptorsForSendAsync(linked.Token);
            var method = descriptors.FindMethod(request.Grpc?.Service ?? "", request.Grpc?.Method ?? "");
            streaming = method?.ServerStreaming == true;
            // Messages arrive on the sender's thread; Progress posts each to this one, in order.
            IProgress<(GrpcDecodedMessage, DateTime)>? progress = null;
            if (streaming)
            {
                grpc.BeginStream();
                tab.Response = ApiResponseViewModel.GrpcReceiving(method!);
                tab.ResponseSection = GrpcMessagesSection;
                progress = new Progress<(GrpcDecodedMessage Message, DateTime At)>(entry => grpc.StreamReceived(entry.Message, entry.At));
            }
            else grpc.ClearStream();
            reply = await Sender.SendGrpcAsync(request, sent, environment, descriptors,
                progress is null ? null : message => { progress.Report((message, DateTime.Now)); return Task.CompletedTask; }, linked.Token);
            if (streaming) grpc.EndStream(reply.MessageCount == 1 ? "1 message, then " + reply.Status.Text : $"{reply.MessageCount:N0} messages, then {reply.Status.Text}");
            var response = reply.ToApiResponse();
            var checks = request.Tests.Count == 0 && request.Captures.Count == 0 ? ChecksOutcome.Empty
                : await Task.Run(() => ResponseChecks.Evaluate(request, response, new VariableResolver(sent?.Variables, environment?.Variables)), linked.Token);
            checks = await StoreCapturesAsync(checks, collection, environment);
            tab.ShowResponse(ApiResponseViewModel.FromGrpc(reply), checks);
            if (streaming && tab.ResponseSection != ApiRequestTabViewModel.TestsSection) tab.ResponseSection = GrpcMessagesSection;
            Status = $"{reply.Status.Text} in {reply.ElapsedMilliseconds:N0} ms"
                + (streaming ? $" · {reply.MessageCount:N0} messages" : "")
                + (reply.UnknownFields > 0 ? " · " + GrpcReply.UnknownFieldsText(reply.UnknownFields) : "")
                + (checks.Tests.Count > 0 ? " · " + checks.Summary : "");
            await RecordResponseAsync(tab, request, response, sent, environment);
        }
        catch (Exception exception) when (exception is ApiRequestException or GrpcDescriptorException)
        {
            if (streaming) grpc.EndStream("Stopped: " + exception.Message);
            tab.Response = ApiResponseViewModel.Failed(exception.Message);
            Status = "The call failed: " + exception.Message;
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            if (streaming) grpc.EndStream($"Cancelled after {grpc.Received:N0} messages.");
            tab.Response = streaming && grpc.Received > 0 ? ApiResponseViewModel.GrpcCancelled() : ApiResponseViewModel.Failed("Cancelled before a reply arrived.");
            Status = "Call cancelled";
        }
        if (_lifetime.IsCancellationRequested) return;
        await KeepRenewedTokensAsync(tab, request, requestToken, collection, sent, collectionToken);
        History.Insert(0, new HistoryEntry { Request = request, CollectionId = collection?.Id, StatusCode = reply?.HttpStatus, ElapsedMilliseconds = reply?.ElapsedMilliseconds ?? 0 });
        while (History.Count > ApiStore.HistoryLimit) History.RemoveAt(History.Count - 1);
        await SaveQuietlyAsync(() => _store.SaveHistoryAsync(History, _lifetime.Token), "History");
    }

    /// <summary>The response section that lists a server stream's messages.</summary>
    public const string GrpcMessagesSection = "Messages";

    internal void CopyGrpcurl(ApiRequestTabViewModel tab, bool includeCredentials)
    {
        try
        {
            var command = GrpcurlExporter.Export(tab.ToModel(), FindCollection(tab.CollectionId), CurrentEnvironment, CurlShell.Bash, includeCredentials);
            CopyText(command, includeCredentials ? "Copied as a grpcurl command, with credentials. Paste it only where it is safe to." : "Copied as a grpcurl command. Credentials and secret variables were left as placeholders.");
        }
        catch (ApiRequestException exception) { Status = exception.Message; }
    }
}
