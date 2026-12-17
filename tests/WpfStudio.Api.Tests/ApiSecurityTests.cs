using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Tests;

public sealed class ApiSecurityTests
{
    [Fact]
    public void CurlExporterQuotesUnsafeMethodStrings()
    {
        var request = new ApiRequest
        {
            Method = "POST; whoami",
            Url = "https://example.com/api",
        };
        var command = CurlExporter.Export(request, null, null);
        Assert.StartsWith("curl -X 'POST; WHOAMI' 'https://example.com/api'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void CurlExporterUsesFormStringForNonFileMultipartRowsToPreventLocalFileReads()
    {
        var request = new ApiRequest
        {
            Method = "POST",
            Url = "https://example.com/upload",
            BodyMode = BodyMode.Multipart,
            Form =
            [
                new KeyValue("bio", "@/etc/passwd") { IsFile = false },
                new KeyValue("note", "<secret.txt") { IsFile = false },
                new KeyValue("avatar", "/tmp/pic.png") { IsFile = true },
            ],
        };

        var command = CurlExporter.Export(request, null, null);
        Assert.Contains("--form-string 'bio=@/etc/passwd'", command, StringComparison.Ordinal);
        Assert.Contains("--form-string 'note=<secret.txt'", command, StringComparison.Ordinal);
        Assert.Contains("-F 'avatar=@/tmp/pic.png'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void CurlExporterResolvesApiKeyHeaderNameBeforeCheckingExplicitHeaders()
    {
        var collection = new ApiCollection
        {
            Variables =
            [
                new("headerName", "X-Api-Key"),
                new("emptyHeader", "   "),
            ],
        };
        var overridden = new ApiRequest
        {
            Url = "https://example.com/items",
            Headers = [new("x-api-key", "explicit-value")],
            Auth = new ApiAuth
            {
                Kind = AuthKind.ApiKey,
                KeyLocation = ApiKeyLocation.Header,
                KeyName = "{{headerName}}",
                KeyValue = "auth-value",
            },
        };
        var overriddenCommand = CurlExporter.Export(overridden, collection, null);
        Assert.Contains("-H 'x-api-key: explicit-value'", overriddenCommand, StringComparison.Ordinal);
        Assert.DoesNotContain("auth-value", overriddenCommand, StringComparison.Ordinal);

        var blankHeader = new ApiRequest
        {
            Url = "https://example.com/items",
            Auth = new ApiAuth
            {
                Kind = AuthKind.ApiKey,
                KeyLocation = ApiKeyLocation.Header,
                KeyName = "{{emptyHeader}}",
                KeyValue = "auth-value",
            },
        };
        var blankCommand = CurlExporter.Export(blankHeader, collection, null);
        Assert.DoesNotContain("auth-value", blankCommand, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiImporterExportScrubsMixedTemplateSecretsWhilePreservingPureReferences()
    {
        var collection = new ApiCollection
        {
            Name = "Secrets",
            Auth = new ApiAuth
            {
                Kind = AuthKind.Bearer,
                Token = "{{prefix}}SUPER_SECRET{{suffix}}",
                Password = "{{purePassword}}",
                KeyValue = "{{a}}LEAK{{b}}",
            },
            Proxy = new ProxyOverride
            {
                Mode = ProxyOverrideMode.Custom,
                Address = "http://proxy:8080",
                Password = "{{p1}}PROXY_SECRET{{p2}}",
            },
        };

        var exported = ApiImporter.Export(collection, null);
        Assert.DoesNotContain("SUPER_SECRET", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("LEAK", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("PROXY_SECRET", exported, StringComparison.Ordinal);
        Assert.Contains("{{purePassword}}", exported, StringComparison.Ordinal);
    }
}

public sealed class TokenSecurityTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-api-tokens-" + Guid.NewGuid().ToString("N"));

    private sealed class ReversingProtector : ISecretProtector
    {
        public string Protect(string value) => new(value.Reverse().ToArray());
        public string Unprotect(string value) => new(value.Reverse().ToArray());
    }

    [Fact]
    public async Task OAuthSecretsAndTokensAndCapturedSecretsAreProtectedOnDiskAndLeftOutOfExports()
    {
        var (client, password, access, refresh, captured) = (TestSecrets.Make("client"), TestSecrets.Make("password"), TestSecrets.Make("access"), TestSecrets.Make("refresh"), TestSecrets.Make("captured"));
        var oauth = new OAuthSettings { ClientId = "app", ClientSecret = client, Password = password, Token = new OAuthToken { AccessToken = access, RefreshToken = refresh } };
        var collection = new ApiCollection
        {
            Name = "Tokens",
            Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = oauth },
            Requests = [new ApiRequest { Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = ApiJson.Clone(oauth) } }],
        };
        // A capture marked secret creates a secret variable, which every store and export already protects.
        var outcome = ResponseChecks.Evaluate(new ApiRequest { Captures = [new ResponseCapture { Variable = "token", Source = CaptureSource.Body, Secret = true }] },
            new ApiResponse { StatusCode = 200, Text = captured, Body = System.Text.Encoding.UTF8.GetBytes(captured) }, VariableResolver.Empty);
        ResponseChecks.Apply(outcome.Captures, collection.Variables, out _);

        var store = new ApiStore(_directory, new ReversingProtector());
        await store.SaveCollectionAsync(collection);
        await store.SaveSessionAsync(new SessionFile { Tabs = [new SessionTab { Request = collection.Requests[0] }] });
        var onDisk = string.Concat(Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        foreach (var secret in new[] { client, password, access, refresh, captured }) Assert.DoesNotContain(secret, onDisk, StringComparison.Ordinal);

        var loaded = Assert.Single(await new ApiStore(_directory, new ReversingProtector()).LoadCollectionsAsync());
        Assert.Equal(access, loaded.Auth.OAuth!.Token!.AccessToken);
        Assert.Equal(refresh, loaded.Requests[0].Auth.OAuth!.Token!.RefreshToken);
        Assert.Equal(client, loaded.Auth.OAuth.ClientSecret);
        Assert.Equal(captured, loaded.Variables.Single().Value);

        foreach (var exported in new[] { ApiImporter.Export(collection, null), HttpFile.Export(collection), WpfStudio.Api.Export.PostmanExporter.Export(collection) })
            foreach (var secret in new[] { client, password, access, refresh, captured }) Assert.DoesNotContain(secret, exported, StringComparison.Ordinal);
    }

    [Fact]
    public void CopyAsWithoutCredentialsLeavesTypedCredentialHeadersOut()
    {
        var (bearer, key, cookie, proxy) = (TestSecrets.Make("bearer"), TestSecrets.Make("key"), TestSecrets.Make("cookie"), TestSecrets.Make("proxy"));
        var request = new ApiRequest
        {
            Url = "https://api.example.com/items",
            Headers =
            [
                new KeyValue("Authorization", "Bearer " + bearer), new KeyValue("X-Api-Key", key), new KeyValue("Cookie", "session=" + cookie),
                new KeyValue("Proxy-Authorization", "Basic " + proxy), new KeyValue("X-Auth-Token", "{{token}}"), new KeyValue("Accept", "application/json"),
            ],
        };
        var environment = new ApiEnvironment { Variables = [new KeyValue("token", TestSecrets.Make("variable")) { Secret = true }] };

        foreach (var (target, _) in WpfStudio.Api.Export.RequestSnippets.Targets)
        {
            var copied = WpfStudio.Api.Export.RequestSnippets.Generate(target, request, null, environment);
            foreach (var secret in new[] { bearer, key, cookie, proxy, environment.Variables[0].Value }) Assert.DoesNotContain(secret, copied, StringComparison.Ordinal);
            Assert.Contains("application/json", copied, StringComparison.Ordinal);
            Assert.Contains("{{token}}", copied, StringComparison.Ordinal);
        }

        var snapshot = RequestSnapshot.Create(request, null, environment, includeSecrets: false);
        Assert.Equal("Bearer <credential>", snapshot.Headers.Single(header => header.Key == "Authorization").Value);
        Assert.Contains(bearer, WpfStudio.Api.Export.RequestSnippets.Generate(WpfStudio.Api.Export.SnippetTarget.CurlBash, request, null, environment, includeSecrets: true), StringComparison.Ordinal);
    }

    [Fact]
    public void TestResultsAndRunReportsDoNotSpellOutSecretVariables()
    {
        var secret = TestSecrets.Make("expected");
        var response = new ApiResponse { StatusCode = 200, Text = $$"""{"token":"other","echo":"{{secret}}"}""", Body = System.Text.Encoding.UTF8.GetBytes($$"""{"token":"other","echo":"{{secret}}"}"""), IsJson = true };
        var request = new ApiRequest
        {
            Name = "Check",
            Tests =
            [
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.token", Operator = TestOperator.Equals, Expected = "{{secretValue}}" },
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.echo", Operator = TestOperator.Equals, Expected = "{{secretValue}}" },
                new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "{{plain}}" },
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.token", Operator = TestOperator.Equals, Expected = "{{jwt}}" },
            ],
        };
        // A long secret is cut short in messages; what is left of it must not show either.
        var jwt = string.Concat(Enumerable.Repeat(TestSecrets.Make("jwt"), 20));
        var variables = new VariableResolver([new KeyValue("plain", "other")], [new KeyValue("secretValue", secret) { Secret = true }, new KeyValue("jwt", jwt) { Secret = true }]);

        var outcome = ResponseChecks.Evaluate(request, response, variables);

        Assert.Equal([false, true, true, false], outcome.Tests.Select(test => test.Passed));
        Assert.All(outcome.Tests, test => Assert.DoesNotContain(jwt[..32], test.Description + test.Message + test.Actual, StringComparison.Ordinal));
        Assert.Contains("{{secretValue}}", outcome.Tests[0].Description, StringComparison.Ordinal);
        Assert.Contains("other", outcome.Tests[2].Description, StringComparison.Ordinal);
        var report = new RunReport { Collection = "Secrets", Planned = 1 };
        report.Results.Add(new RequestRunResult { Name = "Check", Method = "GET", Url = "https://example.com", StatusCode = 200, Tests = outcome.Tests });
        foreach (var text in outcome.Tests.SelectMany(test => new[] { test.Description, test.Message, test.Actual }).Append(RunReportExporter.ToJson(report)).Append(RunReportExporter.ToJUnitXml(report)))
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
