using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

/// <summary>
/// What a coding agent reads back from a send, in the order the API client's agent send goes: learn the request, send it, check the
/// response and store its captures, learn what the send made secret, and only then clean what the agent is given.
/// </summary>
public sealed class AgentRedactorTests
{
    private static string Json(string body, params string[] headers) => TestServer.Response(200, "OK", body, ["Content-Type: application/json", .. headers]);

    [Fact]
    public async Task AValueCapturedIntoASecretVariableIsTakenOutOfTheResponse()
    {
        var captured = TestSecrets.Make("session");
        await using var server = new TestServer((_, _) => Json($$"""{"token":"{{captured}}","user":"ann"}"""));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var request = new ApiRequest
        {
            Url = server.Address + "/login", Method = "POST",
            Captures = [new ResponseCapture { Variable = "session", Source = CaptureSource.JsonValue, Expression = "$.token", Secret = true }],
        };
        // The capture makes a new secret variable in the environment, as the API client stores it.
        var environment = new List<KeyValue> { new("base", server.Address) };
        var collection = new ApiCollection { Requests = [request] };
        var redactor = new AgentRedactor();
        redactor.Learn(request, collection, collection.Variables, environment);

        var response = await sender.SendAsync(request, collection, null, CancellationToken.None);
        var checks = ResponseChecks.Evaluate(request, response, new VariableResolver(collection.Variables, environment));
        var stored = ResponseChecks.Apply(checks.Captures, environment, out var changed);
        Assert.True(changed);
        redactor.LearnAfterSend(request, collection, collection.Variables, environment, response, stored);

        var text = redactor.Clean(response.Text);
        Assert.DoesNotContain(captured, text, StringComparison.Ordinal);
        Assert.Equal("""{"token":"{{session}}","user":"ann"}""", text);
    }

    [Fact]
    public void ASecretCaptureThatWasNotStoredIsTakenOutAsWell()
    {
        var captured = TestSecrets.Make("session");
        var capture = new CaptureResult(new ResponseCapture { Variable = "session", Secret = true }, true, captured, "");
        var redactor = new AgentRedactor();
        redactor.LearnAfterSend(new ApiRequest(), null, null, null, null, [capture]);
        Assert.Equal("token (redacted).", redactor.Clean($"token {captured}."));
    }

    [Fact]
    public async Task ARenewedTokenAndItsNewRefreshTokenAreTakenOutWhenTheServerEchoesThem()
    {
        var (old, fresh, rotated) = (TestSecrets.Make("old"), TestSecrets.Make("fresh"), TestSecrets.Make("rotated"));
        await using var server = new TestServer((request, _) => request.Target == "/token"
            ? Json(JsonSerializer.Serialize(new Dictionary<string, object> { ["access_token"] = fresh, ["token_type"] = "bearer", ["expires_in"] = 3600, ["refresh_token"] = rotated }))
            : Json(JsonSerializer.Serialize(new { authorization = request.Header("Authorization"), refresh = rotated })));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var request = new ApiRequest
        {
            Url = server.Address + "/me",
            Auth = new ApiAuth
            {
                Kind = AuthKind.OAuth2,
                OAuth = new OAuthSettings
                {
                    Grant = OAuthGrant.AuthorizationCode, TokenUrl = server.Address + "/token", ClientId = "app",
                    Token = new OAuthToken { AccessToken = old, RefreshToken = "used-once", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
                },
            },
        };
        var redactor = new AgentRedactor();
        redactor.Learn(request, null, null, null);

        var response = await sender.SendAsync(request, null, null, CancellationToken.None);
        Assert.Equal(fresh, request.Auth.OAuth!.Token!.AccessToken);
        redactor.LearnAfterSend(request, null, null, null, response, null);

        var text = redactor.Clean(response.Text);
        Assert.DoesNotContain(fresh, text, StringComparison.Ordinal);
        Assert.DoesNotContain(rotated, text, StringComparison.Ordinal);
        Assert.Equal("""{"authorization":"Bearer (redacted)","refresh":"(redacted)"}""", text);
    }

    [Fact]
    public async Task ACookieTheServerSetsIsTakenOutWhereTheBodyRepeatsIt()
    {
        var cookie = TestSecrets.Make("cookie");
        await using var server = new TestServer((_, _) => Json($$"""{"sid":"{{cookie}}"}""", $"Set-Cookie: sid={cookie}; Path=/"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var request = new ApiRequest { Url = server.Address + "/login" };
        var redactor = new AgentRedactor();
        redactor.Learn(request, null, null, null);

        var response = await sender.SendAsync(request, null, null, CancellationToken.None);
        redactor.LearnAfterSend(request, null, null, null, response, null);

        Assert.Equal("""{"sid":"(redacted)"}""", redactor.Clean(response.Text));
    }

    [Fact]
    public void EveryCredentialOfTheRequestIsLearnedBeforeItIsSent()
    {
        var (clientSecret, password, headerValue, queryValue, proxyPassword, apiKey) =
            (TestSecrets.Make("client"), TestSecrets.Make("password"), TestSecrets.Make("header"), TestSecrets.Make("query"), TestSecrets.Make("proxy"), TestSecrets.Make("key"));
        var request = new ApiRequest
        {
            Headers = [new("X-Trace", headerValue) { Secret = true }, new("X-Api-Key", "{{key}}")],
            Query = [new("sig", queryValue) { Secret = true }],
            Proxy = new ProxyOverride { Mode = ProxyOverrideMode.Custom, Password = proxyPassword },
            Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { Grant = OAuthGrant.Password, ClientId = "app", ClientSecret = clientSecret, UserName = "ann", Password = password } },
        };
        var environment = new List<KeyValue> { new("key", apiKey) };
        var redactor = new AgentRedactor();
        redactor.Learn(request, null, null, environment);

        var text = redactor.Clean(string.Join(" ", clientSecret, password, headerValue, queryValue, proxyPassword, apiKey));
        Assert.Equal(string.Join(" ", Enumerable.Repeat(AgentRedactor.Redacted, 6)), text);
    }

    [Fact]
    public void ALongerSecretIsTakenOutWholeWhenAShorterOneStartsIt()
    {
        var shorter = TestSecrets.Make("short");
        var longer = shorter + "-and-more";
        var redactor = new AgentRedactor();
        redactor.Learn(new ApiRequest(), null, [new("old", shorter) { Secret = true }], null);
        redactor.Learn(new ApiRequest(), null, [new("token", longer) { Secret = true }], null);
        Assert.Equal("{{token}} {{old}}", redactor.Clean(longer + " " + shorter));
    }
}
