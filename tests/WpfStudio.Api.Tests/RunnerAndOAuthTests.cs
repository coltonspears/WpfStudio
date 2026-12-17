using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

public sealed class CollectionRunnerTests
{
    private static string Json(string body, int status = 200) => TestServer.Response(status, status == 200 ? "OK" : "Unauthorized", body, "Content-Type: application/json");

    /// <summary>A login that hands out a token, and an API that wants it.</summary>
    private static TestServer Api(string token) => new((request, _) => request.Target switch
    {
        "/login" => Json($$$"""{"token":"{{{token}}}","user":{"id":5}}"""),
        "/me" when request.Header("Authorization") == "Bearer " + token => Json("""{"id":5,"name":"Ann"}"""),
        "/me" => Json("""{"error":"no"}""", 401),
        _ => Json("{}"),
    });

    private static ApiCollection Collection(string address) => new()
    {
        Name = "Shop",
        Variables = [new("baseUrl", address)],
        Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = "{{token}}" },
        Folders =
        [
            new ApiFolder
            {
                Name = "Account",
                Requests =
                [
                    new ApiRequest
                    {
                        Name = "Log in", Method = "POST", Url = "{{baseUrl}}/login", Auth = new ApiAuth { Kind = AuthKind.None },
                        Tests = [new ResponseTest { Subject = TestSubject.Status, Expected = "200" }],
                        Captures = [new ResponseCapture { Variable = "token", Expression = "$.token", Secret = true }, new ResponseCapture { Variable = "userId", Expression = "$.user.id" }],
                    },
                    new ApiRequest
                    {
                        Name = "Who am I", Url = "{{baseUrl}}/me", Auth = new ApiAuth { Kind = AuthKind.Inherit },
                        Tests = [new ResponseTest { Subject = TestSubject.Status, Expected = "200" }, new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.id", Expected = "{{userId}}" }],
                    },
                ],
            },
        ],
        Requests = [new ApiRequest { Name = "Ping", Url = "{{baseUrl}}/ping" }],
    };

    [Fact]
    public async Task CapturesFlowFromOneRequestToTheNextInSidebarOrder()
    {
        var token = TestSecrets.Make("token");
        await using var server = Api(token);
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = Collection(server.Address);
        var environment = new ApiEnvironment { Name = "Dev", Variables = [new("other", "1")] };
        var progress = new List<RunProgress>();
        var report = await new CollectionRunner(sender).RunAsync(collection, null, environment, new RunOptions(), new SynchronousProgress<RunProgress>(progress.Add), CancellationToken.None);

        Assert.Equal(["Log in", "Who am I", "Ping"], report.Results.Select(result => result.Name));
        Assert.Equal("Account", report.Results[0].Folder);
        Assert.True(report.Succeeded, report.Summary);
        Assert.Equal(3, report.Tests);
        Assert.Equal(3, report.TestsPassed);
        Assert.StartsWith("3 requests: 3 passed · 3 of 3 tests passed", report.Summary, StringComparison.Ordinal);
        Assert.Equal(6, progress.Count);
        // The run worked on copies: the caller's environment is untouched until it stores what the report says.
        Assert.DoesNotContain(environment.Variables, variable => variable.Key == "token");
        var captured = report.CapturedVariables.ToDictionary(variable => variable.Key, variable => variable);
        Assert.Equal(token, captured["token"].Value);
        Assert.True(captured["token"].Secret);
        Assert.Equal("5", captured["userId"].Value);
    }

    [Fact]
    public async Task StopOnFailureIterationsAndAFolderRun()
    {
        await using var server = Api(TestSecrets.Make("token"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = Collection(server.Address);
        // The login's token is not captured, so the next request is refused.
        collection.Folders[0].Requests[0].Captures.Clear();
        var runner = new CollectionRunner(sender);

        var stopped = await runner.RunAsync(collection, null, null, new RunOptions { StopOnFailure = true, Iterations = 2 }, null, CancellationToken.None);
        Assert.Equal(2, stopped.Results.Count);
        Assert.True(stopped.StoppedOnFailure);
        Assert.Equal(RunOutcome.Failed, stopped.Results[1].Outcome);
        Assert.Equal(4, stopped.NotRun);
        Assert.False(stopped.Succeeded);
        Assert.Contains("stopped at the first failure", stopped.Summary, StringComparison.Ordinal);
        var failure = stopped.Results[1].Tests.First(test => !test.Passed);
        Assert.Equal("401", failure.Actual);

        var all = await runner.RunAsync(collection, collection.Folders[0], null, new RunOptions { Iterations = 2, DelayMilliseconds = 5 }, null, CancellationToken.None);
        Assert.Equal(4, all.Results.Count);
        Assert.Equal([1, 1, 2, 2], all.Results.Select(result => result.Iteration));
        Assert.Equal("Account", all.Folder);
        Assert.Equal(2, all.Failed);
    }

    [Fact]
    public async Task ARequestThatCannotBeSentIsAnErrorAndCancellingStopsTheRun()
    {
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection { Name = "Broken", Requests = [new ApiRequest { Name = "No address", Url = "" }, new ApiRequest { Name = "Unknown", Url = "{{nowhere}}/x" }] };
        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions(), null, CancellationToken.None);
        Assert.Equal(2, report.Errors);
        Assert.Contains("Enter an address", report.Results[0].Error, StringComparison.Ordinal);

        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var cancelled = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions(), null, cancel.Token);
        Assert.True(cancelled.Cancelled);
        Assert.Empty(cancelled.Results);
        Assert.Contains("cancelled", cancelled.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportsExportAsJsonAndJUnitWithoutTheValuesThatPassedThrough()
    {
        var token = TestSecrets.Make("token");
        await using var server = Api(token);
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = Collection(server.Address);
        collection.Requests[0].Tests.Add(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "pong\u0001" });
        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions(), null, CancellationToken.None);

        var json = RunReportExporter.ToJson(report);
        Assert.DoesNotContain(token, json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(RunReportExporter.JsonFormat, document.RootElement.GetProperty("format").GetString());
        Assert.Equal(1, document.RootElement.GetProperty("totals").GetProperty("failed").GetInt32());
        Assert.Equal("{{baseUrl}}/login", document.RootElement.GetProperty("results")[0].GetProperty("url").GetString());

        var xml = RunReportExporter.ToJUnitXml(report);
        Assert.DoesNotContain(token, xml, StringComparison.Ordinal);
        var junit = XDocument.Parse(xml).Root!;
        Assert.Equal("testsuites", junit.Name.LocalName);
        Assert.Equal("7", junit.Attribute("tests")!.Value);
        Assert.Equal("1", junit.Attribute("failures")!.Value);
        Assert.Equal(3, junit.Elements("testsuite").Count());
        var failed = junit.Descendants("failure").Single();
        Assert.Contains("does not contain", failed.Attribute("message")!.Value, StringComparison.Ordinal);
        Assert.Equal("Shop.Ping", failed.Parent!.Attribute("classname")!.Value);
    }

    /// <summary>Reports progress on the calling thread, so a test sees every report before the run returns.</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public sealed class OAuthTests
{
    private static string Token(string access, int expires = 3600, string? refresh = null) => TestServer.Response(200, "OK",
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["access_token"] = access, ["token_type"] = "bearer", ["expires_in"] = expires, ["refresh_token"] = refresh }), "Content-Type: application/json");

    private static Dictionary<string, string> Form(string body) =>
        body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2)).ToDictionary(parts => Uri.UnescapeDataString(parts[0].Replace('+', ' ')), parts => parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "");

    [Fact]
    public async Task ClientCredentialsAreExchangedForATokenBeforeTheRequestIsSent()
    {
        var (secret, access, refresh) = (TestSecrets.Make("secret"), TestSecrets.Make("access"), TestSecrets.Make("refresh"));
        await using var server = new TestServer((request, _) => request.Target == "/token" ? Token(access, refresh: refresh) : TestServer.Response(200, "OK", "{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var settings = new OAuthSettings { TokenUrl = server.Address + "/token", ClientId = "my app", ClientSecret = secret, Scopes = "read write", Audience = "{{audience}}" };
        var collection = new ApiCollection { Variables = [new("audience", "https://api")], Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = settings } };
        var request = new ApiRequest { Url = server.Address + "/items", Auth = new ApiAuth { Kind = AuthKind.Inherit } };

        await sender.SendAsync(request, collection, null, CancellationToken.None);
        var requests = server.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        var form = Form(requests[0].Body);
        Assert.Equal("client_credentials", form["grant_type"]);
        Assert.Equal("read write", form["scope"]);
        Assert.Equal("https://api", form["audience"]);
        Assert.False(form.ContainsKey("client_secret"));
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("my+app:" + Uri.EscapeDataString(secret))), requests[0].Header("Authorization"));
        Assert.Equal("Bearer " + access, requests[1].Header("Authorization"));
        Assert.Equal(access, settings.Token!.AccessToken);
        Assert.Equal(refresh, settings.Token.RefreshToken);
        Assert.NotNull(settings.Token.ExpiresAt);

        // The token is reused while it is good.
        await sender.SendAsync(request, collection, null, CancellationToken.None);
        Assert.Equal(3, server.Requests.Count);
    }

    [Fact]
    public async Task AnExpiredTokenIsRenewedWithItsRefreshTokenAndThePasswordGrantSendsTheClientInTheBody()
    {
        var (old, fresh, password) = (TestSecrets.Make("old"), TestSecrets.Make("fresh"), TestSecrets.Make("password"));
        await using var server = new TestServer((request, _) => request.Target == "/token" ? Token(fresh) : TestServer.Response(200, "OK", "{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var settings = new OAuthSettings
        {
            Grant = OAuthGrant.Password, TokenUrl = server.Address + "/token", ClientId = "app", ClientAuthentication = OAuthClientAuthentication.Body, UserName = "ann", Password = password,
            Token = new OAuthToken { AccessToken = old, RefreshToken = "keep-me", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
        };
        var request = new ApiRequest { Url = server.Address + "/items", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = settings } };
        await sender.SendAsync(request, null, null, CancellationToken.None);
        var form = Form(server.Requests.First().Body);
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("keep-me", form["refresh_token"]);
        Assert.Equal("app", form["client_id"]);
        Assert.Equal(fresh, settings.Token!.AccessToken);
        Assert.Equal("keep-me", settings.Token.RefreshToken);

        var direct = await OAuthClient.RequestTokenAsync(sender, new OAuthContext(settings, request, null, null), null, null, CancellationToken.None);
        Assert.Equal(fresh, direct.AccessToken);
        var passwordForm = Form(server.Requests.Last().Body);
        Assert.Equal("password", passwordForm["grant_type"]);
        Assert.Equal("ann", passwordForm["username"]);
        Assert.Equal(password, passwordForm["password"]);
    }

    [Fact]
    public async Task ARunReturnsTheTokensItRenewedForRequestsWithTheirOwnSignIn()
    {
        var (old, fresh, rotated) = (TestSecrets.Make("old"), TestSecrets.Make("fresh"), TestSecrets.Make("rotated"));
        await using var server = new TestServer((request, _) => request.Target == "/token" ? Token(fresh, refresh: rotated) : TestServer.Response(200, "OK", "{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var settings = new OAuthSettings
        {
            Grant = OAuthGrant.AuthorizationCode, TokenUrl = server.Address + "/token", ClientId = "app",
            Token = new OAuthToken { AccessToken = old, RefreshToken = "used-once", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
        };
        var collection = new ApiCollection
        {
            Name = "Own sign-in",
            Requests = [new ApiRequest { Name = "Items", Url = server.Address + "/items", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = settings } }, new ApiRequest { Name = "Open", Url = server.Address + "/open" }],
        };

        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Iterations = 2 }, null, CancellationToken.None);

        Assert.True(report.Succeeded);
        Assert.Single(server.Requests, request => request.Target == "/token");
        var (id, token) = Assert.Single(report.RequestTokens);
        Assert.Equal(collection.Requests[0].Id, id);
        Assert.Equal((fresh, rotated), (token.AccessToken, token.RefreshToken));
        Assert.Equal(old, settings.Token.AccessToken);
        Assert.Null(report.CollectionToken);
    }

    [Fact]
    public async Task ARenewalThatReturnsTheSameAccessTokenIsStillReturnedToKeep()
    {
        var (same, rotated) = (TestSecrets.Make("same"), TestSecrets.Make("rotated"));
        await using var server = new TestServer((request, _) => request.Target == "/token" ? Token(same, refresh: rotated) : TestServer.Response(200, "OK", "{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        OAuthSettings Expired() => new()
        {
            Grant = OAuthGrant.AuthorizationCode, TokenUrl = server.Address + "/token", ClientId = "app",
            Token = new OAuthToken { AccessToken = same, RefreshToken = "used-once", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
        };
        var collection = new ApiCollection
        {
            Name = "Same access token", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = Expired() },
            Requests = [new ApiRequest { Name = "Own", Url = server.Address + "/own", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = Expired() } }, new ApiRequest { Name = "Inherits", Url = server.Address + "/inherits" }],
        };

        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions(), null, CancellationToken.None);

        Assert.True(report.Succeeded);
        // The server has spent both old refresh tokens: without the new ones the next renewal would be refused.
        Assert.Equal((same, rotated), (report.CollectionToken?.AccessToken, report.CollectionToken?.RefreshToken));
        Assert.True(report.CollectionToken!.ExpiresAt > DateTimeOffset.UtcNow);
        var (id, token) = Assert.Single(report.RequestTokens);
        Assert.Equal(collection.Requests[0].Id, id);
        Assert.Equal((same, rotated), (token.AccessToken, token.RefreshToken));
    }

    [Fact]
    public async Task ARefusedTokenRequestSaysWhyAndTheAuthorizationCodeGrantNeedsAPerson()
    {
        await using var server = new TestServer((_, _) => TestServer.Response(401, "Unauthorized", """{"error":"invalid_client","error_description":"Unknown client"}""", "Content-Type: application/json"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var request = new ApiRequest { Url = server.Address + "/items", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { TokenUrl = server.Address + "/token", ClientId = "x" } } };
        var refused = await Assert.ThrowsAsync<ApiRequestException>(() => sender.SendAsync(request, null, null, CancellationToken.None));
        Assert.Contains("invalid_client: Unknown client", refused.Message, StringComparison.Ordinal);

        request.Auth.OAuth!.Grant = OAuthGrant.AuthorizationCode;
        var needsPerson = await Assert.ThrowsAsync<ApiRequestException>(() => sender.SendAsync(request, null, null, CancellationToken.None));
        Assert.Contains("Get new token", needsPerson.Message, StringComparison.Ordinal);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task TheAuthorizationCodeGrantUsesPkceAndAListenerOnLoopbackThatChecksState()
    {
        var access = TestSecrets.Make("access");
        string? challenge = null;
        await using var provider = new TestServer((request, _) =>
        {
            var form = Form(request.Body);
            var verified = challenge is not null && form.GetValueOrDefault("code") == "the-code"
                && Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_') == challenge;
            return verified ? Token(access) : TestServer.Response(400, "Bad Request", """{"error":"invalid_grant"}""", "Content-Type: application/json");
        });
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var settings = new OAuthSettings { Grant = OAuthGrant.AuthorizationCode, AuthorizationUrl = provider.Address + "/authorize?tenant=a", TokenUrl = provider.Address + "/token", ClientId = "desktop" };
        var browser = Task.CompletedTask;
        string? redirectSent = null;
        var answers = new List<(int Status, string Body)>();
        void OpenBrowser(Uri address)
        {
            var query = OAuthClient.ParseQuery(address.Query).ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.Equal("a", query["tenant"]);
            Assert.Equal("code", query["response_type"]);
            Assert.Equal("S256", query["code_challenge_method"]);
            challenge = query["code_challenge"];
            redirectSent = query["redirect_uri"];
            Assert.StartsWith("http://127.0.0.1:", redirectSent, StringComparison.Ordinal);
            // The browser: a stray request, a forged state, then the real answer.
            browser = Task.Run(async () =>
            {
                using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
                foreach (var target in new[] { redirectSent.Replace("/callback", "/favicon.ico", StringComparison.Ordinal), redirectSent + "?code=evil&state=forged", redirectSent + "?code=the-code&state=" + Uri.EscapeDataString(query["state"]) })
                {
                    using var response = await client.GetAsync(new Uri(target));
                    answers.Add(((int)response.StatusCode, await response.Content.ReadAsStringAsync()));
                }
            });
        }

        var token = await OAuthClient.RequestTokenAsync(sender, new OAuthContext(settings, null, null, null), OpenBrowser, null, CancellationToken.None, TimeSpan.FromSeconds(20));
        await browser;
        Assert.Equal(access, token.AccessToken);
        Assert.Equal([404, 400, 200], answers.Select(answer => answer.Status));
        Assert.DoesNotContain("evil", answers[1].Body, StringComparison.Ordinal);
        Assert.Equal(redirectSent, Form(provider.Requests.Single().Body)["redirect_uri"]);
        // The listener is gone once the answer came.
        using var after = new HttpClient(new HttpClientHandler { UseProxy = false });
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => after.GetAsync(new Uri(redirectSent!)));
    }

    [Fact]
    public async Task TheSignInGivesUpAfterItsTimeoutWhenTheBrowserFailsAndForAnAddressOffThisComputer()
    {
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var settings = new OAuthSettings { Grant = OAuthGrant.AuthorizationCode, AuthorizationUrl = "http://127.0.0.1:9/authorize", TokenUrl = "http://127.0.0.1:9/token", ClientId = "desktop" };
        var context = new OAuthContext(settings, null, null, null);
        var timedOut = await Assert.ThrowsAsync<ApiRequestException>(() => OAuthClient.RequestTokenAsync(sender, context, _ => { }, null, CancellationToken.None, TimeSpan.FromMilliseconds(300)));
        Assert.Contains("No sign-in came back", timedOut.Message, StringComparison.Ordinal);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var noBrowser = await Assert.ThrowsAsync<ApiRequestException>(() => OAuthClient.RequestTokenAsync(sender, context, _ => throw new InvalidOperationException("no browser"), null, CancellationToken.None, TimeSpan.FromMinutes(5)));
        Assert.Contains("could not be opened", noBrowser.Message, StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OAuthClient.RequestTokenAsync(sender, context, _ => { }, null, cancel.Token, TimeSpan.FromMinutes(5)));

        settings.RedirectUri = "http://example.com/callback";
        var remote = await Assert.ThrowsAsync<ApiRequestException>(() => OAuthClient.RequestTokenAsync(sender, context, _ => { }, null, CancellationToken.None, TimeSpan.FromSeconds(1)));
        Assert.Contains("127.0.0.1 or localhost", remote.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpiryIsDescribedAndTheHeaderUsesTheTokensType()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal("No token yet.", OAuthClient.DescribeExpiry(null, now));
        Assert.StartsWith("Expires in 58 minutes", OAuthClient.DescribeExpiry(new OAuthToken { AccessToken = "a", ExpiresAt = now.AddMinutes(58).AddSeconds(5) }, now), StringComparison.Ordinal);
        Assert.StartsWith("Expired 3 minutes ago", OAuthClient.DescribeExpiry(new OAuthToken { AccessToken = "a", ExpiresAt = now.AddMinutes(-3).AddSeconds(-5) }, now), StringComparison.Ordinal);
        Assert.True(OAuthClient.IsExpired(new OAuthToken { AccessToken = "a", ExpiresAt = now.AddSeconds(10) }, now));
        Assert.Equal("Bearer abc", ApiRequestBuilder.AuthorizationFor(new OAuthToken { AccessToken = "abc", TokenType = "bearer" }));
        Assert.Equal("MAC abc", ApiRequestBuilder.AuthorizationFor(new OAuthToken { AccessToken = "abc", TokenType = "MAC" }));
        Assert.Null(ApiRequestBuilder.AuthorizationFor(new OAuthToken()));
    }
}
