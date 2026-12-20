using System.IO;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The API client as an agent uses it: its saved requests, sent as the Send button sends them, with tests, captures, renewed tokens, and
/// history kept as for the user's own sends. What goes back to the agent has every credential taken out first. Called on the UI thread.
/// </summary>
public sealed partial class ApiClientViewModel
{
    private const int MostBodyForAgent = 200_000;

    public async Task<StudioApiCatalog> CatalogForAgentAsync()
    {
        await InitializeAsync();
        var requests = _collections
            .SelectMany(collection => collection.AllRequests().Select(entry => new StudioApiRequest(
                entry.Request.Id,
                entry.Request.Name,
                entry.Request.Method.Trim().ToUpperInvariant(),
                entry.Request.Url,
                collection.Name,
                entry.Path.Count == 0 ? null : string.Join(" / ", entry.Path.Select(folder => folder.Name)),
                entry.Request.Tests.Count)))
            .ToArray();
        return new StudioApiCatalog(
            requests,
            [.. Environments.Where(environment => environment.Id.Length > 0).Select(environment => environment.Name)],
            CurrentEnvironment?.Name);
    }

    /// <param name="environmentName">Null for the active environment, empty for none.</param>
    /// <param name="refusal">Given the saved request's method, why it may not be sent; asked before anything else is done with it.</param>
    public async Task<StudioApiResponse> SendForAgentAsync(
        string requestId,
        string? environmentName,
        Func<string, string?> refusal,
        CancellationToken cancellationToken)
    {
        await InitializeAsync();
        var (collection, saved) = _collections
            .SelectMany(item => item.AllRequests().Select(entry => (Collection: item, entry.Request)))
            .FirstOrDefault(entry => entry.Request.Id == requestId);
        if (collection is null || saved is null)
        {
            throw new InvalidOperationException($"No saved request has the id '{requestId}'. api_requests_list lists them.");
        }

        if (refusal(saved.Method) is { } refused)
        {
            throw new InvalidOperationException(refused);
        }

        var environment = environmentName is null
            ? CurrentEnvironment
            : environmentName.Length == 0
                ? null
                : Environments.FirstOrDefault(e => e.Id.Length > 0 && e.Name.Equals(environmentName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"The API client has no environment named '{environmentName}'. Its environments are: {string.Join(", ", Environments.Where(e => e.Id.Length > 0).Select(e => e.Name))}.");

        var request = ApiJson.Clone(saved);
        var sent = ApiJson.Clone(collection);
        var requestToken = request.Auth.OAuth?.Token;
        var collectionToken = sent.Auth.OAuth?.Token;
        var redactor = new AgentRedactor();
        redactor.Learn(request, sent, sent.Variables, environment?.Variables);
        redactor.LearnCredential(Sender.ProxyFor(request, sent).Configuration.Password);
        string Clean(string? text) => redactor.Clean(text);

        Status = $"Sending {request.Method} {request.Url} for an agent…";
        ApiResponse? response = null;
        StudioApiResponse result;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            response = await Sender.SendAsync(request, sent, environment, linked.Token);
            var checks = request.Tests.Count == 0 && request.Captures.Count == 0
                ? ChecksOutcome.Empty
                : await Task.Run(
                    () => ResponseChecks.Evaluate(request, response, new VariableResolver(sent.Variables, environment?.Variables)),
                    linked.Token);
            checks = await StoreCapturesAsync(checks, collection, environment);
            redactor.LearnAfterSend(request, sent, collection.Variables, environment?.Variables, response, checks.Captures);
            Status = $"{response.StatusCode} {response.ReasonPhrase} in {response.ElapsedMilliseconds:N0} ms, sent for an agent"
                + (checks.Tests.Count > 0 ? " · " + checks.Summary : "");
            result = new StudioApiResponse(
                request.Method.Trim().ToUpperInvariant(),
                Clean(response.Address?.ToString() ?? request.Url),
                response.StatusCode,
                response.ReasonPhrase,
                response.ElapsedMilliseconds,
                [.. response.Headers.Select(header => new StudioApiHeader(
                    header.Key,
                    AgentRedactor.IsCredentialHeader(header.Key) ? AgentRedactor.Redacted : Clean(header.Value)))],
                response.MediaType,
                Clean(response.Text.Length > MostBodyForAgent ? response.Text[..MostBodyForAgent] : response.Text),
                response.Truncated || response.Text.Length > MostBodyForAgent,
                [.. checks.Tests.Select(test => new StudioApiTest(Clean(test.Description), test.Passed, test.Passed ? null : Clean(test.Message)))],
                [.. checks.Captures.Where(capture => capture.Captured).Select(capture => capture.Capture.Variable.Trim())],
                [.. response.Warnings.Select(Clean)],
                null);
        }
        catch (ApiRequestException exception)
        {
            Status = "The request failed: " + exception.Message;
            redactor.LearnAfterSend(request, sent, collection.Variables, environment?.Variables, response, null);
            result = Failed(request, Clean(request.Url), Clean(exception.Message));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Status = "The request failed: " + exception.Message;
            redactor.LearnAfterSend(request, sent, collection.Variables, environment?.Variables, response, null);
            result = Failed(request, Clean(request.Url), Clean(exception.Message));
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            Status = "Request cancelled";
            throw;
        }

        if (!_lifetime.IsCancellationRequested)
        {
            await KeepRenewedTokensForAgentAsync(saved.Id, request, requestToken, collection, sent, collectionToken);
            History.Insert(0, new HistoryEntry
            {
                Request = request,
                CollectionId = collection.Id,
                StatusCode = response?.StatusCode,
                ElapsedMilliseconds = response?.ElapsedMilliseconds ?? 0,
            });
            while (History.Count > ApiStore.HistoryLimit)
            {
                History.RemoveAt(History.Count - 1);
            }

            await SaveQuietlyAsync(() => _store.SaveHistoryAsync(History, _lifetime.Token), "History");
        }

        return result;
    }

    private static StudioApiResponse Failed(ApiRequest request, string address, string error) => new(
        request.Method.Trim().ToUpperInvariant(),
        address,
        null,
        null,
        0,
        [],
        null,
        null,
        false,
        [],
        [],
        [],
        error);

    /// <summary>A renewed token is kept on the saved request or its collection, as when the user sends it, so that the next send uses it.</summary>
    private async Task KeepRenewedTokensForAgentAsync(
        string id,
        ApiRequest request,
        OAuthToken? requestToken,
        ApiCollection collection,
        ApiCollection sent,
        OAuthToken? collectionToken)
    {
        if (request.Auth.OAuth?.Token is { } token
            && !ReferenceEquals(token, requestToken)
            && StoreMerge.SetRequestToken(collection, id, token))
        {
            await UpdateCollectionAsync(collection, saved => StoreMerge.SetRequestToken(saved, id, token));
        }

        if (sent.Auth.OAuth?.Token is { } renewed
            && !ReferenceEquals(renewed, collectionToken)
            && StoreMerge.SetCollectionToken(collection, renewed))
        {
            await UpdateCollectionAsync(collection, saved => StoreMerge.SetCollectionToken(saved, renewed));
        }
    }
}
