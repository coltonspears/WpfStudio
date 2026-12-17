using System.IO;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The API client as an agent uses it: its saved requests, sent as the Send button sends them, with tests, captures, renewed tokens and
/// history kept as for the user's own sends. What goes back to the agent has every credential taken out first. Called on the UI thread.
/// </summary>
public sealed partial class ApiClientViewModel
{
    private const string RedactedForAgent = "(redacted)";
    private const int MostBodyForAgent = 200_000;

    public async Task<StudioApiCatalog> CatalogForAgentAsync()
    {
        await InitializeAsync();
        var requests = _collections.SelectMany(collection => collection.AllRequests().Select(entry => new StudioApiRequest(entry.Request.Id, entry.Request.Name,
            entry.Request.Method.Trim().ToUpperInvariant(), entry.Request.Url, collection.Name, entry.Path.Count == 0 ? null : string.Join(" / ", entry.Path.Select(folder => folder.Name)),
            entry.Request.Tests.Count))).ToArray();
        return new(requests, [.. Environments.Where(environment => environment.Id.Length > 0).Select(environment => environment.Name)], CurrentEnvironment?.Name);
    }

    /// <param name="environmentName">Null for the active environment, empty for none.</param>
    /// <param name="refusal">Given the saved request's method, why it may not be sent; asked before anything else is done with it.</param>
    public async Task<StudioApiResponse> SendForAgentAsync(string requestId, string? environmentName, Func<string, string?> refusal, CancellationToken cancellationToken)
    {
        await InitializeAsync();
        var (collection, saved) = _collections.SelectMany(collection => collection.AllRequests().Select(entry => (Collection: collection, entry.Request)))
            .FirstOrDefault(entry => entry.Request.Id == requestId);
        if (collection is null || saved is null) throw new InvalidOperationException($"No saved request has the id '{requestId}'. api_requests_list lists them.");
        if (refusal(saved.Method) is { } refused) throw new InvalidOperationException(refused);
        var environment = environmentName is null ? CurrentEnvironment
            : environmentName.Length == 0 ? null
            : Environments.FirstOrDefault(e => e.Id.Length > 0 && e.Name.Equals(environmentName, StringComparison.OrdinalIgnoreCase))
              ?? throw new InvalidOperationException($"The API client has no environment named '{environmentName}'. Its environments are: {string.Join(", ", Environments.Where(e => e.Id.Length > 0).Select(e => e.Name))}.");
        // The sender renews OAuth tokens on what it is given: it gets copies, and new tokens are copied back as for a tab.
        var request = ApiJson.Clone(saved);
        var sent = ApiJson.Clone(collection);
        var requestToken = request.Auth.OAuth?.Token;
        var collectionToken = sent.Auth.OAuth?.Token;
        var variables = new VariableResolver(sent.Variables, environment?.Variables);
        var secrets = SecretsOf(request, sent, variables);
        string Clean(string? text) => Redact(variables.Redact(text), secrets);
        Status = $"Sending {request.Method} {request.Url} for an agent…";
        ApiResponse? response = null;
        StudioApiResponse result;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            response = await Sender.SendAsync(request, sent, environment, linked.Token);
            var checks = request.Tests.Count == 0 && request.Captures.Count == 0 ? ChecksOutcome.Empty
                : await Task.Run(() => ResponseChecks.Evaluate(request, response, new VariableResolver(sent.Variables, environment?.Variables)), linked.Token);
            checks = await StoreCapturesAsync(checks, collection, environment);
            Status = $"{response.StatusCode} {response.ReasonPhrase} in {response.ElapsedMilliseconds:N0} ms, sent for an agent" + (checks.Tests.Count > 0 ? " · " + checks.Summary : "");
            result = new(request.Method.Trim().ToUpperInvariant(), Clean(response.Address?.ToString() ?? request.Url), response.StatusCode, response.ReasonPhrase, response.ElapsedMilliseconds,
                [.. response.Headers.Select(header => new StudioApiHeader(header.Key, IsCredentialHeader(header.Key) ? RedactedForAgent : Clean(header.Value)))],
                // Far more than an agent is given, cut before the secrets are taken out so that none is cut in half where it shows.
                response.MediaType, Clean(response.Text.Length > MostBodyForAgent ? response.Text[..MostBodyForAgent] : response.Text), response.Truncated || response.Text.Length > MostBodyForAgent,
                [.. checks.Tests.Select(test => new StudioApiTest(Clean(test.Description), test.Passed, test.Passed ? null : Clean(test.Message)))],
                [.. checks.Captures.Where(capture => capture.Captured).Select(capture => capture.Capture.Variable.Trim())],
                [.. response.Warnings.Select(Clean)], null);
        }
        catch (ApiRequestException exception) { Status = "The request failed: " + exception.Message; result = Failed(request, Clean(exception.Message)); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Status = "The request failed: " + exception.Message;
            result = Failed(request, Clean(exception.Message));
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested) { Status = "Request cancelled"; throw; }
        if (!_lifetime.IsCancellationRequested)
        {
            await KeepRenewedTokensForAgentAsync(saved.Id, request, requestToken, collection, sent, collectionToken);
            History.Insert(0, new HistoryEntry { Request = request, CollectionId = collection.Id, StatusCode = response?.StatusCode, ElapsedMilliseconds = response?.ElapsedMilliseconds ?? 0 });
            while (History.Count > ApiStore.HistoryLimit) History.RemoveAt(History.Count - 1);
            await SaveQuietlyAsync(() => _store.SaveHistoryAsync(History, _lifetime.Token), "History");
        }
        return result;
    }

    private static StudioApiResponse Failed(ApiRequest request, string error) =>
        new(request.Method.Trim().ToUpperInvariant(), request.Url, null, null, 0, [], null, null, false, [], [], [], error);

    /// <summary>A renewed token is kept on the saved request or its collection, as when the user sends it, so that the next send uses it.</summary>
    private async Task KeepRenewedTokensForAgentAsync(string id, ApiRequest request, OAuthToken? requestToken, ApiCollection collection, ApiCollection sent, OAuthToken? collectionToken)
    {
        if (request.Auth.OAuth?.Token is { } token && !ReferenceEquals(token, requestToken) && StoreMerge.SetRequestToken(collection, id, token))
            await UpdateCollectionAsync(collection, saved => StoreMerge.SetRequestToken(saved, id, token));
        if (sent.Auth.OAuth?.Token is { } renewed && !ReferenceEquals(renewed, collectionToken) && StoreMerge.SetCollectionToken(collection, renewed))
            await UpdateCollectionAsync(collection, saved => StoreMerge.SetCollectionToken(saved, renewed));
    }

    /// <summary>
    /// Credentials that are not secret variables: the sign-in's token, password or key, an OAuth token, and the values of credential headers,
    /// as sent. A server can echo any of them back, so each is taken out of whatever goes to the agent.
    /// </summary>
    private static List<string> SecretsOf(ApiRequest request, ApiCollection collection, VariableResolver variables)
    {
        var auth = ApiRequestBuilder.EffectiveAuth(request, collection);
        var values = new List<string> { auth.Token, auth.Password, auth.KeyValue, auth.OAuth?.Token?.AccessToken ?? "", auth.OAuth?.Token?.RefreshToken ?? "" };
        values.AddRange(request.Headers.Where(row => row.Enabled && IsCredentialHeader(row.Key)).Select(row => row.Value));
        var resolved = values.Select(value => variables.Resolve(value).Trim()).ToList();
        // Basic sign-in goes out as the encoded pair, which is what an echo would show.
        if (auth.Kind == AuthKind.Basic && (auth.UserName.Length > 0 || auth.Password.Length > 0))
            resolved.Add(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(variables.Resolve(auth.UserName) + ":" + variables.Resolve(auth.Password))));
        return [.. resolved.Where(value => value.Length >= 4).Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Length)];
    }

    private static string Redact(string text, IReadOnlyList<string> secrets)
    {
        foreach (var secret in secrets) text = text.Replace(secret, RedactedForAgent, StringComparison.Ordinal);
        return text;
    }

    /// <summary>The headers "Copy as" leaves out: sign-in, cookies, and any whose name says it holds a key, token, secret or session.</summary>
    private static bool IsCredentialHeader(string name) =>
        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) || name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
        || PostmanScripts.LooksSecret(name) || name.Contains("auth", StringComparison.OrdinalIgnoreCase);
}
