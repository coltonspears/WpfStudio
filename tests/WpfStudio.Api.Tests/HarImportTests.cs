using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>
/// HAR captures, written by hand here. Every credential is made at run time by <see cref="TestSecrets"/> (a literal
/// would read as a leak to the repository's secret scanner), and the tests that hold one search the whole result for it.
/// </summary>
public sealed class HarImportTests
{
    private static JsonObject Entry(string method, string url, IEnumerable<(string Name, string Value)>? headers = null, JsonObject? postData = null, string? mime = "application/json", string? resourceType = null)
    {
        var entry = new JsonObject
        {
            ["startedDateTime"] = "2026-12-17T10:00:00.000Z",
            ["request"] = new JsonObject
            {
                ["method"] = method,
                ["url"] = url,
                ["httpVersion"] = "HTTP/2",
                ["headers"] = new JsonArray((headers ?? []).Select(header => (JsonNode)new JsonObject { ["name"] = header.Name, ["value"] = header.Value }).ToArray()),
                ["queryString"] = new JsonArray(),
                ["cookies"] = new JsonArray(),
            },
            ["response"] = new JsonObject
            {
                ["status"] = 200,
                ["content"] = mime is null ? new JsonObject { ["size"] = 0 } : new JsonObject { ["size"] = 2, ["mimeType"] = mime, ["text"] = "{}" },
            },
        };
        if (postData is not null) entry["request"]!["postData"] = postData;
        if (resourceType is not null) entry["_resourceType"] = resourceType;
        return entry;
    }

    private static string Har(IEnumerable<JsonNode?> entries, string? title = "Shop checkout") => new JsonObject
    {
        ["log"] = new JsonObject
        {
            ["version"] = "1.2",
            ["creator"] = new JsonObject { ["name"] = "WebInspector", ["version"] = "537.36" },
            ["pages"] = title is null ? new JsonArray() : new JsonArray(new JsonObject { ["id"] = "page_1", ["title"] = title }),
            ["entries"] = new JsonArray(entries.ToArray()),
        },
    }.ToJsonString();

    private static ImportResult Import(params JsonNode?[] entries) => ApiImporter.Import(Har(entries), "C:/captures/checkout.har");

    private static List<ApiRequest> Requests(ImportResult result) => result.Collection!.AllRequests().Select(entry => entry.Request).ToList();

    /// <summary>Everything an import produced, as text, to search for a value that must not be there.</summary>
    private static string Everything(ImportResult result) => JsonSerializer.Serialize(result, ApiJson.Options) + string.Join("\n", result.Warnings) + result.Collection?.Name;

    private static JsonObject Post(string mime, string? text = null, params (string Name, string Value, string? FileName)[] parameters)
    {
        var post = new JsonObject { ["mimeType"] = mime };
        if (text is not null) post["text"] = text;
        if (parameters.Length > 0)
            post["params"] = new JsonArray(parameters.Select(row => (JsonNode)(row.FileName is null ? new JsonObject { ["name"] = row.Name, ["value"] = row.Value } : new JsonObject { ["name"] = row.Name, ["fileName"] = row.FileName, ["contentType"] = "image/png" })).ToArray());
        return post;
    }

    // ------------------------------------------------------------------ requests

    [Fact]
    public void EachEntryBecomesARequestWithItsMethodAddressAndHeaders()
    {
        var result = Import(Entry("get", "https://shop.example.com/api/orders/7", [("Accept", "application/json"), ("X-Request-Id", "r-1")]));
        var request = Assert.Single(Requests(result));
        Assert.Equal("GET", request.Method);
        Assert.Equal("{{baseUrl}}/api/orders/7", request.Url);
        Assert.Equal(["Accept: application/json", "X-Request-Id: r-1"], request.Headers.Select(header => $"{header.Key}: {header.Value}"));
        Assert.Equal("HAR 1.2", result.Format);
        Assert.Equal("HAR 1.2", result.Collection!.Source!.Format);
        Assert.Null(result.Environment);
    }

    [Fact]
    public void TheQueryBecomesRowsAsTheAddressBarHoldsThem()
    {
        var request = Assert.Single(Requests(Import(Entry("GET", "https://shop.example.com/search?q=red%20shoes&page=2&flag"))));
        Assert.Equal("{{baseUrl}}/search", request.Url);
        Assert.Equal(["q=red%20shoes", "page=2", "flag="], request.Query.Select(row => $"{row.Key}={row.Value}"));
    }

    [Theory]
    [InlineData(":authority")]
    [InlineData(":path")]
    [InlineData("Host")]
    [InlineData("Content-Length")]
    [InlineData("Connection")]
    [InlineData("accept-encoding")]
    [InlineData("Origin")]
    [InlineData("Referer")]
    [InlineData("User-Agent")]
    [InlineData("sec-ch-ua")]
    [InlineData("Sec-Fetch-Mode")]
    [InlineData("Priority")]
    [InlineData("Pragma")]
    [InlineData("Cache-Control")]
    [InlineData("Upgrade-Insecure-Requests")]
    public void HeadersTheBrowserSetsForItselfAreLeftOut(string name)
    {
        var result = Import(Entry("GET", "https://shop.example.com/a", [(name, "x"), ("Accept", "*/*")]));
        Assert.Equal(["Accept"], Assert.Single(Requests(result)).Headers.Select(header => header.Key));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("Left out 1 header the browser sets", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Accept")]
    [InlineData("Accept-Language")]
    [InlineData("If-None-Match")]
    [InlineData("X-Requested-With")]
    [InlineData("Section")]
    public void OtherHeadersAreKeptWithTheirValues(string name)
    {
        var result = Import(Entry("GET", "https://shop.example.com/a", [(name, "value-1")]));
        var header = Assert.Single(Assert.Single(Requests(result)).Headers);
        Assert.Equal((name, "value-1"), (header.Key, header.Value));
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("browser sets", StringComparison.Ordinal));
    }

    [Fact]
    public void LeftOutHeadersAreCountedInOneWarningAcrossRequests()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/a", [("Host", "shop.example.com"), ("User-Agent", "x"), ("sec-fetch-site", "same-origin")]),
            Entry("GET", "https://shop.example.com/b", [("Referer", "https://shop.example.com/")]));
        Assert.Single(result.Warnings, warning => warning.StartsWith("Left out 4 headers the browser sets for itself", StringComparison.Ordinal));
    }

    [Fact]
    public void AContentTypeHeaderIsKeptForATextBody()
    {
        var request = Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/a", [("Content-Type", "application/json; charset=utf-8")], Post("application/json", "{\"a\":1}")))));
        Assert.Equal((BodyMode.Json, "{\"a\":1}"), (request.BodyMode, request.Body));
        Assert.Equal("application/json; charset=utf-8", Assert.Single(request.Headers).Value);
    }

    // ------------------------------------------------------------------ credentials

    [Theory]
    [InlineData("Cookie", "cookie")]
    [InlineData("Authorization", "authorization")]
    [InlineData("Proxy-Authorization", "proxyAuthorization")]
    [InlineData("X-Api-Key", "xApiKey")]
    [InlineData("apikey", "apikey")]
    [InlineData("X-Auth-Token", "xAuthToken")]
    [InlineData("X-Client-Secret", "xClientSecret")]
    [InlineData("x-csrf-token", "xCsrfToken")]
    public void CredentialHeadersBecomeEmptySecretVariables(string name, string variable)
    {
        var value = TestSecrets.Make("live");
        var result = Import(Entry("GET", "https://shop.example.com/me", [(name, value)]));
        var header = Assert.Single(Assert.Single(Requests(result)).Headers);
        Assert.Equal(name, header.Key);
        Assert.Equal("{{" + variable + "}}", header.Value);
        var created = Assert.Single(result.Collection!.Variables, row => row.Key == variable);
        Assert.True(created.Secret);
        Assert.Equal("", created.Value);
        Assert.DoesNotContain(value, Everything(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAuthorizationHeaderKeepsItsSchemeWordButNotItsCredential()
    {
        // The scheme word is assembled so that no line of this file reads as a recorded credential.
        var token = TestSecrets.Make("jwt");
        var result = Import(Entry("GET", "https://shop.example.com/me", [("Authorization", string.Concat("Bea", "rer ", token))]));
        Assert.Equal("Bearer {{authorization}}", Assert.Single(Assert.Single(Requests(result)).Headers).Value);
        Assert.DoesNotContain(token, Everything(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAuthorizationValueWithoutASchemeBecomesTheVariableAlone()
    {
        var token = TestSecrets.Make("opaque");
        var result = Import(Entry("GET", "https://shop.example.com/me", [("Authorization", token)]));
        Assert.Equal("{{authorization}}", Assert.Single(Assert.Single(Requests(result)).Headers).Value);
    }

    [Theory]
    [InlineData("api_key", "apiKey")]
    [InlineData("apiKey", "apiKey")]
    [InlineData("access_token", "accessToken")]
    [InlineData("client_secret", "clientSecret")]
    [InlineData("password", "password")]
    public void CredentialQueryParametersBecomeVariables(string name, string variable)
    {
        var value = TestSecrets.Make("query");
        var result = Import(Entry("GET", $"https://shop.example.com/items?page=2&{name}={value}"));
        var request = Assert.Single(Requests(result));
        Assert.Equal(["page=2", $"{name}={{{{{variable}}}}}"], request.Query.Select(row => $"{row.Key}={row.Value}"));
        Assert.DoesNotContain(value, Everything(result), StringComparison.Ordinal);
        Assert.True(Assert.Single(result.Collection!.Variables, row => row.Key == variable).Secret);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("keyword")]
    [InlineData("sort")]
    public void OrdinaryQueryParametersKeepTheirValues(string name)
    {
        var result = Import(Entry("GET", $"https://shop.example.com/items?{name}=blue"));
        Assert.Equal("blue", Assert.Single(Assert.Single(Requests(result)).Query).Value);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("Credentials", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Collection!.Variables, row => row.Secret);
    }

    [Fact]
    public void TheWarningNamesTheVariablesToFillInOnce()
    {
        var (cookie, token) = (TestSecrets.Make("session"), TestSecrets.Make("token"));
        var result = Import(
            Entry("GET", "https://shop.example.com/a", [("Cookie", cookie), ("Authorization", string.Concat("Bas", "ic ", token))]),
            Entry("GET", "https://shop.example.com/b", [("Cookie", cookie + "-2")]));
        var warning = Assert.Single(result.Warnings, text => text.StartsWith("Credentials", StringComparison.Ordinal));
        Assert.Contains("{{cookie}}, {{authorization}}", warning, StringComparison.Ordinal);
        Assert.Equal(2, result.Collection!.Variables.Count(row => row.Secret));
        Assert.DoesNotContain(cookie, Everything(result), StringComparison.Ordinal);
        Assert.DoesNotContain(token, Everything(result), StringComparison.Ordinal);
    }

    [Fact]
    public void ACredentialInARequestThatIsLeftOutCreatesNoVariable()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/logo.png", [("Cookie", TestSecrets.Make("c"))], mime: "image/png"),
            Entry("GET", "https://shop.example.com/api"));
        Assert.DoesNotContain(result.Collection!.Variables, row => row.Secret);
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith("Credentials", StringComparison.Ordinal));
    }

    [Fact]
    public void AUserNameAndPasswordInTheAddressAreRemoved()
    {
        var password = TestSecrets.Make("pw");
        var result = Import(Entry("GET", $"https://admin:{password}@shop.example.com/admin?x=1"));
        Assert.Equal("{{baseUrl}}/admin", Assert.Single(Requests(result)).Url);
        Assert.Equal("https://shop.example.com", result.Collection!.Variables.Single(row => row.Key == "baseUrl").Value);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("A user name and password in 1 address", StringComparison.Ordinal));
        Assert.DoesNotContain(password, Everything(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAtSignInThePathIsNotTakenForAUserName()
    {
        var result = Import(Entry("GET", "https://shop.example.com/users/@me"));
        Assert.Equal("{{baseUrl}}/users/@me", Assert.Single(Requests(result)).Url);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("user name", StringComparison.Ordinal));
    }

    [Fact]
    public void CredentialPropertiesOfAJsonBodyBecomeVariables()
    {
        var password = TestSecrets.Make("pw");
        var body = new JsonObject { ["user"] = "ada", ["password"] = password, ["nested"] = new JsonObject { ["refresh_token"] = TestSecrets.Make("rt") } }.ToJsonString();
        var result = Import(Entry("POST", "https://shop.example.com/login", [("Content-Type", "application/json")], Post("application/json", body)));
        var sent = JsonNode.Parse(Assert.Single(Requests(result)).Body)!;
        Assert.Equal("ada", sent["user"]!.GetValue<string>());
        Assert.Equal("{{password}}", sent["password"]!.GetValue<string>());
        Assert.Equal("{{refreshToken}}", sent["nested"]!["refresh_token"]!.GetValue<string>());
        Assert.DoesNotContain(password, Everything(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AJsonBodyWithoutCredentialsIsKeptExactlyAsSent()
    {
        const string body = "{ \"name\": \"Ada\",\n  \"count\": 2 }";
        Assert.Equal(body, Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/a", postData: Post("application/json", body))))).Body);
    }

    [Fact]
    public void NoCredentialFromAnyPlaceSurvivesTheImport()
    {
        var values = Enumerable.Range(0, 7).Select(index => TestSecrets.Make("v" + index)).ToArray();
        var result = Import(
            Entry("POST", $"https://u:{values[0]}@shop.example.com/login?token={values[1]}", [("Cookie", values[2]), ("X-Api-Key", values[3])],
                Post("application/x-www-form-urlencoded", null, ("user", "ada", null), ("password", values[4], null))),
            Entry("POST", "https://shop.example.com/session", [("Proxy-Authorization", string.Concat("Bas", "ic ", values[5]))], Post("application/json", "{\"secret\":\"" + values[6] + "\"}")));
        var everything = Everything(result);
        foreach (var value in values) Assert.DoesNotContain(value, everything, StringComparison.Ordinal);
        Assert.Equal(2, Requests(result).Count);
    }

    // ------------------------------------------------------------------ bodies

    [Fact]
    public void FormParametersBecomeFormRowsAsTyped()
    {
        var result = Import(Entry("POST", "https://shop.example.com/form", [("Content-Type", "application/x-www-form-urlencoded")],
            Post("application/x-www-form-urlencoded", "name=Ada+Lovelace&city=K%C3%B6ln", ("name", "Ada+Lovelace", null), ("city", "K%C3%B6ln", null))));
        var request = Assert.Single(Requests(result));
        Assert.Equal(BodyMode.FormUrlEncoded, request.BodyMode);
        Assert.Equal(["name=Ada Lovelace", "city=Köln"], request.Form.Select(row => $"{row.Key}={row.Value}"));
        // The body kind sets the Content-Type itself.
        Assert.Empty(request.Headers);
    }

    [Fact]
    public void AFormBodyRecordedOnlyAsTextBecomesFormRows()
    {
        var request = Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/form", postData: Post("application/x-www-form-urlencoded; charset=UTF-8", "a=1&b=two%20words")))));
        Assert.Equal(BodyMode.FormUrlEncoded, request.BodyMode);
        Assert.Equal(["a=1", "b=two words"], request.Form.Select(row => $"{row.Key}={row.Value}"));
    }

    [Fact]
    public void MultipartFilesAreNamedButTheirContentsAreNotKept()
    {
        var result = Import(Entry("POST", "https://shop.example.com/upload", [("Content-Type", "multipart/form-data; boundary=----x")],
            Post("multipart/form-data; boundary=----x", null, ("title", "Holiday", null), ("photo", "", "C:\\Users\\ada\\beach.png"))));
        var request = Assert.Single(Requests(result));
        Assert.Equal(BodyMode.Multipart, request.BodyMode);
        Assert.Equal(("title", "Holiday", false), (request.Form[0].Key, request.Form[0].Value, request.Form[0].IsFile));
        Assert.Equal(("photo", "", true), (request.Form[1].Key, request.Form[1].Value, request.Form[1].IsFile));
        Assert.Contains("beach.png", request.Form[1].Description, StringComparison.Ordinal);
        Assert.Empty(request.Headers);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("1 file in multipart bodies", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("application/json", BodyMode.Json)]
    [InlineData("application/vnd.api+json", BodyMode.Json)]
    [InlineData("application/xml", BodyMode.Xml)]
    [InlineData("text/plain", BodyMode.Text)]
    [InlineData("application/x-ndjson", BodyMode.Json)]
    public void ATextBodyGetsTheBodyKindOfItsMimeType(string mime, BodyMode mode)
    {
        var request = Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/a", postData: Post(mime, "<a/>")))));
        Assert.Equal((mode, "<a/>"), (request.BodyMode, request.Body));
    }

    [Fact]
    public void ABase64TextBodyIsDecoded()
    {
        var post = Post("application/json", Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"a\":\"é\"}")));
        post["encoding"] = "base64";
        var result = Import(Entry("POST", "https://shop.example.com/a", postData: post));
        Assert.Equal("{\"a\":\"é\"}", Assert.Single(Requests(result)).Body);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("binary", StringComparison.Ordinal));
    }

    [Fact]
    public void ABase64BinaryBodyIsSkippedAndCounted()
    {
        var post = Post("application/octet-stream", Convert.ToBase64String([0, 1, 2, 255]));
        post["encoding"] = "base64";
        var result = Import(Entry("POST", "https://shop.example.com/a", postData: post));
        var request = Assert.Single(Requests(result));
        Assert.Equal((BodyMode.None, ""), (request.BodyMode, request.Body));
        Assert.Contains("1 request body was binary and not imported.", result.Warnings);
    }

    // ------------------------------------------------------------------ what is left out

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/svg+xml")]
    [InlineData("font/woff2")]
    [InlineData("text/css")]
    [InlineData("application/javascript")]
    [InlineData("text/javascript; charset=utf-8")]
    [InlineData("video/mp4")]
    [InlineData("audio/mpeg")]
    public void StaticResponsesAreLeftOutByMimeType(string mime)
    {
        var result = Import(Entry("GET", "https://shop.example.com/asset", mime: mime), Entry("GET", "https://shop.example.com/api/cart"));
        Assert.Equal(["GET /api/cart"], Requests(result).Select(request => request.Name));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("Left out 1 image, font, stylesheet, script or media file", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/html")]
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    public void OtherResponsesAreKept(string mime)
    {
        var result = Import(Entry("GET", "https://shop.example.com/page.js", mime: mime));
        Assert.Single(Requests(result));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith("Left out", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("image", true)]
    [InlineData("font", true)]
    [InlineData("stylesheet", true)]
    [InlineData("script", true)]
    [InlineData("media", true)]
    [InlineData("xhr", false)]
    [InlineData("fetch", false)]
    [InlineData("document", false)]
    public void TheResourceTypeDecidesWhenTheMimeTypeDoesNot(string type, bool leftOut)
    {
        // The address ends in .css: the resource type, when present, is believed over it.
        var result = Import(Entry("GET", "https://shop.example.com/theme.css", mime: null, resourceType: type), Entry("GET", "https://shop.example.com/api"));
        Assert.Equal(leftOut ? 1 : 2, Requests(result).Count);
    }

    [Theory]
    [InlineData("/app.js", true)]
    [InlineData("/styles/site.css", true)]
    [InlineData("/img/logo.PNG", true)]
    [InlineData("/fonts/a.woff2", true)]
    [InlineData("/api/users", false)]
    [InlineData("/api/report.json", false)]
    public void WithoutMimeOrResourceTypeTheExtensionDecides(string path, bool leftOut)
    {
        var result = Import(Entry("GET", "https://shop.example.com" + path + "?v=3", mime: null), Entry("GET", "https://shop.example.com/api"));
        Assert.Equal(leftOut ? 1 : 2, Requests(result).Count);
    }

    [Theory]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("blob:https://shop.example.com/0d6c")]
    public void DataAndBlobAddressesAreLeftOut(string url)
    {
        var result = Import(Entry("GET", url, mime: null), Entry("GET", "https://shop.example.com/api"));
        Assert.Single(Requests(result));
        Assert.Contains(result.Warnings, warning => warning.Contains("1 data: or blob: address", StringComparison.Ordinal));
    }

    [Fact]
    public void WebSocketUpgradesAreLeftOut()
    {
        var byType = Entry("GET", "https://shop.example.com/live", mime: null, resourceType: "websocket");
        var byScheme = Entry("GET", "wss://shop.example.com/socket", mime: null);
        var byHeader = Entry("GET", "https://shop.example.com/hub", [("Upgrade", "websocket"), ("Connection", "Upgrade")], mime: null);
        var result = Import(byType, byScheme, byHeader, Entry("GET", "https://shop.example.com/api"));
        Assert.Equal(["GET /api"], Requests(result).Select(request => request.Name));
        Assert.Contains(result.Warnings, warning => warning.Contains("3 WebSocket connections", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUpgradeHeaderToSomethingElseIsNotAWebSocket()
    {
        Assert.Single(Requests(Import(Entry("GET", "https://shop.example.com/h2", [("Upgrade", "h2c")]))));
    }

    [Fact]
    public void ExactDuplicatesAreLeftOut()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/api/cart"),
            Entry("GET", "https://shop.example.com/api/cart"),
            Entry("POST", "https://shop.example.com/api/cart", postData: Post("application/json", "{\"id\":1}")),
            Entry("POST", "https://shop.example.com/api/cart", postData: Post("application/json", "{\"id\":1}")));
        Assert.Equal(2, Requests(result).Count);
        Assert.Contains(result.Warnings, warning => warning.Contains("2 exact duplicates", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSameAddressWithAnotherMethodBodyOrQueryIsKept()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/api/cart"),
            Entry("DELETE", "https://shop.example.com/api/cart"),
            Entry("GET", "https://shop.example.com/api/cart?page=2"),
            Entry("POST", "https://shop.example.com/api/cart", postData: Post("application/json", "{\"id\":1}")),
            Entry("POST", "https://shop.example.com/api/cart", postData: Post("application/json", "{\"id\":2}")));
        Assert.Equal(5, Requests(result).Count);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatIsLeftOutIsCountedInOneWarning()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/a.png", mime: "image/png"),
            Entry("GET", "https://shop.example.com/b.css", mime: "text/css"),
            Entry("GET", "data:text/plain,hi", mime: null),
            Entry("GET", "https://shop.example.com/api"),
            Entry("GET", "https://shop.example.com/api"));
        Assert.Contains("Left out 2 images, fonts, stylesheets, scripts or media files, 1 data: or blob: address and 1 exact duplicate.", result.Warnings);
    }

    [Fact]
    public void WhenEverythingWouldBeLeftOutEverythingIsImported()
    {
        var result = Import(Entry("GET", "https://cdn.example.com/a.png", mime: "image/png"), Entry("GET", "https://cdn.example.com/b.js", mime: "application/javascript"));
        Assert.Equal(2, Requests(result).Count);
        Assert.Contains(result.Warnings, warning => warning.Contains("so all 2 were imported", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith("Left out 2", StringComparison.Ordinal));
    }

    [Fact]
    public void AMalformedEntryIsSkippedAndCounted()
    {
        var noUrl = Entry("GET", "x");
        ((JsonObject)noUrl["request"]!).Remove("url");
        var noMethod = Entry("GET", "https://shop.example.com/b");
        ((JsonObject)noMethod["request"]!).Remove("method");
        var result = Import(JsonValue.Create("not an entry"), new JsonObject { ["response"] = new JsonObject() }, noUrl, noMethod, Entry("GET", "https://shop.example.com/ok"));
        Assert.Equal(["GET /ok"], Requests(result).Select(request => request.Name));
        Assert.Contains("4 entries could not be read and were skipped.", result.Warnings);
    }

    [Fact]
    public void UnknownFieldsAreIgnored()
    {
        var entry = Entry("GET", "https://shop.example.com/a");
        entry["_initiator"] = new JsonObject { ["type"] = "script", ["stack"] = new JsonArray(1, 2) };
        entry["_priority"] = "High";
        var result = Import(entry);
        Assert.Single(Requests(result));
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public void AnEmptyCaptureGivesAnEmptyCollection()
    {
        var result = Import();
        Assert.Empty(Requests(result));
        Assert.Empty(result.Warnings);
    }

    // ------------------------------------------------------------------ structure

    [Fact]
    public void TheCollectionIsNamedAfterThePageTitle()
    {
        Assert.Equal("Shop checkout", Import(Entry("GET", "https://shop.example.com/a")).Collection!.Name);
    }

    [Fact]
    public void WithoutAPageTitleTheCollectionIsNamedAfterTheFile()
    {
        var result = ApiImporter.Import(Har([Entry("GET", "https://shop.example.com/a")], title: null), "C:\\captures\\my capture.har");
        Assert.Equal("my capture", result.Collection!.Name);
    }

    [Fact]
    public void OneHostGivesABaseUrlVariableAndNoFolders()
    {
        var result = Import(Entry("GET", "https://Shop.example.com:8443/a"), Entry("POST", "https://shop.example.com:8443/b"));
        Assert.Equal("https://shop.example.com:8443", result.Collection!.Variables.Single(row => row.Key == "baseUrl").Value);
        Assert.Equal(["{{baseUrl}}/a", "{{baseUrl}}/b"], result.Collection.Requests.Select(request => request.Url));
        Assert.Empty(result.Collection.Folders);
    }

    [Fact]
    public void SeveralHostsGetAFolderEachAndNoBaseUrl()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/a"),
            Entry("GET", "https://auth.example.com/token"),
            Entry("GET", "https://shop.example.com/b"),
            Entry("GET", "http://shop.example.com/c"));
        var collection = result.Collection!;
        Assert.DoesNotContain(collection.Variables, row => row.Key == "baseUrl");
        Assert.Empty(collection.Requests);
        Assert.Equal(["https://shop.example.com", "auth.example.com", "http://shop.example.com"], collection.Folders.Select(folder => folder.Name));
        Assert.Equal(["https://shop.example.com/a", "https://shop.example.com/b"], collection.Folders[0].Requests.Select(request => request.Url));
    }

    [Fact]
    public void AnotherPortIsAnotherHost()
    {
        var collection = Import(Entry("GET", "http://localhost:5000/a"), Entry("GET", "http://localhost:5001/a")).Collection!;
        Assert.Equal(["localhost:5000", "localhost:5001"], collection.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void EightRequestsToAHostStayTogether()
    {
        var collection = Import(Enumerable.Range(0, 8).Select(index => (JsonNode?)Entry("GET", $"https://shop.example.com/s{index}/x")).ToArray()).Collection!;
        Assert.Empty(collection.Folders);
        Assert.Equal(8, collection.Requests.Count);
    }

    [Fact]
    public void MoreThanEightRequestsToAHostGetAFolderPerFirstPathSegment()
    {
        var paths = new[] { "/api/a", "/", "/auth/login", "/api/b", "/static", "/api/c", "/auth/logout", "/api/d", "/health" };
        var collection = Import(paths.Select(path => (JsonNode?)Entry("GET", "https://shop.example.com" + path)).ToArray()).Collection!;
        Assert.Equal(["api", "auth", "static", "health"], collection.Folders.Select(folder => folder.Name));
        Assert.Equal(["GET /api/a", "GET /api/b", "GET /api/c", "GET /api/d"], collection.Folders[0].Requests.Select(request => request.Name));
        Assert.Equal(["GET /"], collection.Requests.Select(request => request.Name));
    }

    [Fact]
    public void AHostWithManyRequestsGetsPathFoldersInsideItsHostFolder()
    {
        var entries = Enumerable.Range(0, 9).Select(index => (JsonNode?)Entry("GET", $"https://shop.example.com/{(index % 2 == 0 ? "api" : "cart")}/{index}")).Append(Entry("GET", "https://cdn.example.com/x")).ToArray();
        var collection = Import(entries).Collection!;
        Assert.Equal(["shop.example.com", "cdn.example.com"], collection.Folders.Select(folder => folder.Name));
        Assert.Equal(["api", "cart"], collection.Folders[0].Folders.Select(folder => folder.Name));
        Assert.Single(collection.Folders[1].Requests);
    }

    [Fact]
    public void TheOriginalOrderIsKept()
    {
        var names = Requests(Import(Entry("POST", "https://shop.example.com/z"), Entry("GET", "https://shop.example.com/a"), Entry("PUT", "https://shop.example.com/m"))).Select(request => request.Name);
        Assert.Equal(["POST /z", "GET /a", "PUT /m"], names);
    }

    [Fact]
    public void ALongPathIsShortenedInTheName()
    {
        var path = "/api/v2/customers/123456789/orders/987654321/lines/42/adjustments/history";
        var request = Assert.Single(Requests(Import(Entry("GET", "https://shop.example.com" + path + "?q=1"))));
        Assert.Equal("GET /api/…/42/adjustments/history", request.Name);
        Assert.EndsWith(path, request.Url, StringComparison.Ordinal);
    }

    [Fact]
    public void AShortPathIsTheNameAsItIs()
    {
        Assert.Equal("DELETE /api/orders/7", Assert.Single(Requests(Import(Entry("delete", "https://shop.example.com/api/orders/7?force=1")))).Name);
    }

    [Fact]
    public void TwoThousandEntriesAreAllRead()
    {
        var entries = Enumerable.Range(0, 2000).Select(index => (JsonNode?)Entry(index % 3 == 0 ? "POST" : "GET", $"https://shop.example.com/api/items/{index}",
            [("Accept", "application/json"), ("User-Agent", "x"), ("Cookie", "c")], index % 3 == 0 ? Post("application/json", "{\"n\":" + index + "}") : null)).ToArray();
        var result = Import(entries);
        Assert.Equal(2000, Requests(result).Count);
        Assert.Equal(2000, Assert.Single(result.Collection!.Folders).Requests.Count);
        Assert.Contains("Left out 2000 headers the browser sets for itself, such as Host, User-Agent, Referer and sec-*.", result.Warnings);
    }

    // ------------------------------------------------------------------ reading the file

    [Fact]
    public void AStreamIsReadToo()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Har([Entry("GET", "https://shop.example.com/a")])));
        var (collection, _) = HarImporter.Import(stream, "a.har");
        Assert.Equal("GET /a", Assert.Single(collection.Requests).Name);
    }

    [Fact]
    public void AFileOverOneHundredMegabytesIsRefusedBeforeItIsRead()
    {
        using var stream = new HugeStream(HarImporter.MaxBytes + 1);
        var exception = Assert.Throws<FormatException>(() => HarImporter.Import(stream, "big.har"));
        Assert.Contains("larger than 100 MB", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, stream.BytesRead);
    }

    [Fact]
    public void AFileOfExactlyTheLimitIsNotRefusedForItsSize()
    {
        using var stream = new HugeStream(HarImporter.MaxBytes);
        // The stub's bytes are not JSON: what is refused is the content, not the size.
        var exception = Assert.Throws<FormatException>(() => HarImporter.Import(stream, "big.har"));
        Assert.DoesNotContain("larger than", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATruncatedFileSaysWhereAndWhatToDo()
    {
        var text = Har([Entry("GET", "https://shop.example.com/a"), Entry("GET", "https://shop.example.com/b")]);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text[..(text.Length / 2)]));
        var exception = Assert.Throws<FormatException>(() => HarImporter.Import(stream, "cut.har"));
        Assert.Contains("cut short", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Save all as HAR", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATruncatedFileGivenAsTextIsAFormatException()
    {
        var text = Har([Entry("GET", "https://shop.example.com/a")]);
        var exception = Assert.Throws<FormatException>(() => ApiImporter.Import(text[..(text.Length - 20)], "cut.har"));
        Assert.Contains("JSON could not be read", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedJsonIsAFormatException()
    {
        Assert.Throws<FormatException>(() => ApiImporter.Import("{ \"log\": { \"entries\": [ { \"request\": , } ] } }", "bad.har"));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("{ \"log\": { \"entries\": [ x ] } }"));
        Assert.Throws<FormatException>(() => HarImporter.Import(stream, "bad.har"));
    }

    [Fact]
    public void JsonThatIsNotAHarIsRefusedByTheStreamReader()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("{ \"log\": { \"pages\": [] } }"));
        var exception = Assert.Throws<FormatException>(() => HarImporter.Import(stream, "x.har"));
        Assert.Contains("not a HAR", exception.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ review follow-ups

    [Fact]
    public void CredentialsInAJsonBodyLargerThanFourMegabytesAreReplacedToo()
    {
        var (password, token) = (TestSecrets.Make("pw"), TestSecrets.Make("token"));
        var padding = new string('a', 5 * 1024 * 1024);
        var body = new JsonObject { ["blob"] = padding, ["password"] = password, ["nested"] = new JsonArray(new JsonObject { ["access_token"] = token }) }.ToJsonString();
        var result = Import(Entry("POST", "https://shop.example.com/upload", postData: Post("application/json", body)));
        var sent = JsonNode.Parse(Assert.Single(Requests(result)).Body)!;
        Assert.Equal("{{password}}", sent["password"]!.GetValue<string>());
        Assert.Equal("{{accessToken}}", sent["nested"]![0]!["access_token"]!.GetValue<string>());
        Assert.Equal(padding.Length, sent["blob"]!.GetValue<string>().Length);
        var everything = Everything(result);
        Assert.DoesNotContain(password, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(token, everything, StringComparison.Ordinal);
    }

    [Fact]
    public void AScrubbedJsonBodyKeepsItsOtherValuesExactly()
    {
        var password = TestSecrets.Make("pw");
        var body = "{\"password\":\"" + password + "\",\"big\":123456789012345678901234567890,\"small\":1.50,\"text\":\"a\\\"b é\",\"none\":null,\"yes\":true,\"list\":[1,{\"secret\":\"\"}]}";
        var sent = JsonNode.Parse(Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/a", postData: Post("application/json", body))))).Body)!;
        Assert.Equal("123456789012345678901234567890", sent["big"]!.ToJsonString());
        Assert.Equal("1.50", sent["small"]!.ToJsonString());
        Assert.Equal("a\"b é", sent["text"]!.GetValue<string>());
        Assert.Null(sent["none"]);
        Assert.True(sent["yes"]!.GetValue<bool>());
        // An empty credential stays empty: there is nothing to hide.
        Assert.Equal("", sent["list"]![1]!["secret"]!.GetValue<string>());
        Assert.Equal("{{password}}", sent["password"]!.GetValue<string>());
    }

    [Fact]
    public void ABodyThatOnlySaysItIsJsonIsKeptAsText()
    {
        const string body = "{ not json, password: x";
        Assert.Equal(body, Assert.Single(Requests(Import(Entry("POST", "https://shop.example.com/a", postData: Post("application/json", body))))).Body);
    }

    [Fact]
    public void RequestsThatDifferOnlyInAHeaderAreBothKept()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/api/report", [("Accept", "application/json"), ("X-Tenant", "north")]),
            Entry("GET", "https://shop.example.com/api/report", [("Accept", "text/csv"), ("X-Tenant", "north")]),
            Entry("GET", "https://shop.example.com/api/report", [("Accept", "application/json"), ("X-Tenant", "south")]));
        Assert.Equal(3, Requests(result).Count);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public void HeadersInAnotherOrderOrCaseAreStillADuplicate()
    {
        var result = Import(
            Entry("GET", "https://shop.example.com/api/report", [("Accept", "application/json"), ("X-Tenant", "north")]),
            Entry("GET", "https://shop.example.com/api/report", [("x-tenant", "north"), ("accept", "application/json")]));
        Assert.Single(Requests(result));
        Assert.Contains(result.Warnings, warning => warning.Contains("1 exact duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public void HeadersThatAreNotImportedDoNotMakeARequestNew()
    {
        // Another browser header, and another cookie value, which becomes the same variable.
        var result = Import(
            Entry("GET", "https://shop.example.com/api/cart", [("User-Agent", "one"), ("Cookie", TestSecrets.Make("c"))]),
            Entry("GET", "https://shop.example.com/api/cart", [("User-Agent", "two"), ("Cookie", TestSecrets.Make("c"))]));
        Assert.Single(Requests(result));
        Assert.Contains(result.Warnings, warning => warning.Contains("1 exact duplicate", StringComparison.Ordinal));
    }

    /// <summary>A file that says it is large, for the size check, and counts what is read from it.</summary>
    private sealed class HugeStream(long length) : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // Only a little is ever handed out: the stub stands for size, not content.
            var read = (int)Math.Min(Math.Min(count, 16), Math.Max(0, Math.Min(64, length) - Position));
            Array.Fill(buffer, (byte)'x', offset, read);
            Position += read;
            BytesRead += read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
