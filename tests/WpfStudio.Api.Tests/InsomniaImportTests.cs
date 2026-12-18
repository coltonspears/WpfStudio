using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>
/// Insomnia v4 exports written by hand. Credentials are made at run time by <see cref="TestSecrets"/> so that no line
/// of this file reads as a leaked one to the repository's secret scanner.
/// </summary>
public sealed class InsomniaImportTests
{
    private static JsonObject Workspace(string id = "wrk_1", string name = "Shop API") =>
        new() { ["_id"] = id, ["_type"] = "workspace", ["parentId"] = null, ["name"] = name, ["description"] = "The shop", ["scope"] = "collection" };

    private static JsonObject Folder(string id, string parent, string name, double sort = 0) =>
        new() { ["_id"] = id, ["_type"] = "request_group", ["parentId"] = parent, ["name"] = name, ["description"] = "", ["environment"] = new JsonObject(), ["metaSortKey"] = sort };

    private static JsonObject Request(string id, string parent, string name, string url = "https://shop.example.com/a", string method = "GET", double sort = 0, JsonObject? body = null, JsonObject? auth = null, JsonArray? headers = null, JsonArray? parameters = null) => new()
    {
        ["_id"] = id, ["_type"] = "request", ["parentId"] = parent, ["name"] = name, ["method"] = method, ["url"] = url, ["description"] = "",
        ["body"] = body ?? new JsonObject(), ["parameters"] = parameters ?? new JsonArray(), ["headers"] = headers ?? new JsonArray(),
        ["authentication"] = auth ?? new JsonObject(), ["metaSortKey"] = sort,
    };

    private static JsonObject Environment(string id, string parent, string name, JsonObject data, bool isPrivate = false) =>
        new() { ["_id"] = id, ["_type"] = "environment", ["parentId"] = parent, ["name"] = name, ["data"] = data, ["isPrivate"] = isPrivate };

    private static JsonArray Rows(params (string Name, string Value, bool Disabled)[] rows) =>
        new(rows.Select(row => (JsonNode)new JsonObject { ["name"] = row.Name, ["value"] = row.Value, ["disabled"] = row.Disabled }).ToArray());

    private static string Export(params JsonNode[] resources) => new JsonObject
    {
        ["_type"] = "export", ["__export_format"] = 4, ["__export_date"] = "2026-12-17T10:00:00.000Z", ["__export_source"] = "insomnia.desktop.app:v2023.5.8",
        ["resources"] = new JsonArray(resources),
    }.ToJsonString();

    private static ImportResult Import(params JsonNode[] resources) => ApiImporter.Import(Export(resources), "C:/exports/Insomnia_2026-12-17.json");

    private static ApiRequest Only(ImportResult result) => Assert.Single(result.Collection!.AllRequests()).Request;

    private static string Everything(ImportResult result) => JsonSerializer.Serialize(result, ApiJson.Options) + string.Join("\n", result.Warnings);

    // ------------------------------------------------------------------ requests and folders

    [Fact]
    public void AnExportIsReadAsACollectionNamedAfterItsWorkspace()
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "List orders"));
        Assert.Equal("Insomnia v4", result.Format);
        Assert.Equal("Shop API", result.Collection!.Name);
        Assert.Equal("The shop", result.Collection.Description);
        Assert.Equal("List orders", Only(result).Name);
        Assert.Null(result.Environment);
    }

    [Fact]
    public void FoldersNestAtAnyDepthInSortKeyOrder()
    {
        var result = Import(
            Workspace(),
            Folder("fld_b", "wrk_1", "Billing", sort: 20),
            Folder("fld_a", "wrk_1", "Accounts", sort: 10),
            Folder("fld_a1", "fld_a", "Admin", sort: 1),
            Folder("fld_a2", "fld_a1", "Deep", sort: 1),
            Request("req_3", "fld_a2", "Deepest"),
            Request("req_2", "fld_a", "Second", sort: 2),
            Request("req_1", "fld_a", "First", sort: -5),
            Request("req_0", "wrk_1", "At the top"));
        var collection = result.Collection!;
        Assert.Equal(["Accounts", "Billing"], collection.Folders.Select(folder => folder.Name));
        Assert.Equal(["First", "Second"], collection.Folders[0].Requests.Select(request => request.Name));
        Assert.Equal("Deepest", Assert.Single(collection.Folders[0].Folders[0].Folders[0].Requests).Name);
        Assert.Equal("At the top", Assert.Single(collection.Requests).Name);
    }

    [Fact]
    public void EqualSortKeysKeepTheFileOrder()
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "One"), Request("req_2", "wrk_1", "Two"), Request("req_3", "wrk_1", "Three"));
        Assert.Equal(["One", "Two", "Three"], result.Collection!.Requests.Select(request => request.Name));
    }

    [Fact]
    public void AFolderThatIsItsOwnAncestorDoesNotLoop()
    {
        var result = Import(Workspace(), Folder("fld_1", "fld_2", "A"), Folder("fld_2", "fld_1", "B"), Request("req_1", "wrk_1", "Kept"));
        Assert.Equal("Kept", Only(result).Name);
    }

    [Fact]
    public void MethodAddressParametersHeadersAndDescriptionComeAcross()
    {
        var request = Request("req_1", "wrk_1", "Find", "https://shop.example.com/orders/:id?expand=lines", "post",
            headers: Rows(("Accept", "application/json", false), ("X-Debug", "1", true)),
            parameters: Rows(("page", "2", false), ("trace", "on", true)));
        request["description"] = "Finds an order";
        request["pathParameters"] = Rows(("id", "42", false));
        var imported = Only(Import(Workspace(), request));
        Assert.Equal(("POST", "https://shop.example.com/orders/:id", "Finds an order"), (imported.Method, imported.Url, imported.Description));
        Assert.Equal(["expand=lines:True", "page=2:True", "trace=on:False"], imported.Query.Select(row => $"{row.Key}={row.Value}:{row.Enabled}"));
        Assert.Equal(["Accept:True", "X-Debug:False"], imported.Headers.Select(row => $"{row.Key}:{row.Enabled}"));
        Assert.Equal("id=42", Assert.Single(imported.PathParameters) is var parameter ? $"{parameter.Key}={parameter.Value}" : "");
    }

    [Fact]
    public void GrpcAndWebSocketRequestsAreCountedNotImported()
    {
        var grpc = new JsonObject { ["_id"] = "greq_1", ["_type"] = "grpc_request", ["parentId"] = "wrk_1", ["name"] = "Stream prices" };
        var socket = new JsonObject { ["_id"] = "ws-req_1", ["_type"] = "websocket_request", ["parentId"] = "wrk_1", ["name"] = "Live feed" };
        var result = Import(Workspace(), grpc, socket, Request("req_1", "wrk_1", "Plain"));
        Assert.Equal("Plain", Only(result).Name);
        Assert.Contains("2 gRPC or WebSocket requests were not imported: Stream prices, Live feed.", result.Warnings);
    }

    // ------------------------------------------------------------------ templates

    [Theory]
    [InlineData("{{ _.baseUrl }}/orders", "{{baseUrl}}/orders")]
    [InlineData("{{_.baseUrl}}/orders", "{{baseUrl}}/orders")]
    [InlineData("{{ baseUrl }}/orders", "{{baseUrl}}/orders")]
    [InlineData("{{baseUrl}}/orders", "{{baseUrl}}/orders")]
    [InlineData("{{ _.api.host }}/v1", "{{api.host}}/v1")]
    [InlineData("https://shop.example.com/{{ _.version }}/x", "https://shop.example.com/{{version}}/x")]
    public void TemplateVariablesBecomeVariablesHere(string url, string expected)
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "R", url));
        Assert.Equal(expected, Only(result).Url);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("template tag", StringComparison.Ordinal));
    }

    [Fact]
    public void TemplateVariablesInHeadersBodiesAndParametersAreConvertedToo()
    {
        var request = Request("req_1", "wrk_1", "R", body: new JsonObject { ["mimeType"] = "application/json", ["text"] = "{\"user\":\"{{ _.user }}\"}" },
            headers: Rows(("X-Tenant", "{{ _.tenant }}", false)), parameters: Rows(("lang", "{{ lang }}", false)));
        var imported = Only(Import(Workspace(), request));
        Assert.Equal("{{tenant}}", imported.Headers[0].Value);
        Assert.Equal("{{lang}}", imported.Query[0].Value);
        Assert.Equal("{\"user\":\"{{user}}\"}", imported.Body);
    }

    [Fact]
    public void TagsAreLeftAsTextAndCountedWithTheFirstRequestNames()
    {
        var result = Import(
            Workspace(),
            Request("req_1", "wrk_1", "Login", "{{ _.base }}/login?id={% uuid 'v4' %}", sort: 1),
            Request("req_2", "wrk_1", "Profile", sort: 2, headers: Rows(("Authorization", "Bearer {% response 'body', 'req_1', 'b64::JC50b2tlbg==::46b', 'never', 60 %}", false))),
            Request("req_3", "wrk_1", "Cart", "{% now 'iso-8601' %}", sort: 3),
            Request("req_4", "wrk_1", "Checkout", "{% now 'millis' %}", sort: 4),
            Request("req_5", "wrk_1", "Plain", sort: 5));
        var requests = result.Collection!.Requests;
        Assert.Equal("{{base}}/login", requests[0].Url);
        Assert.Equal("{% uuid 'v4' %}", requests[0].Query[0].Value);
        Assert.Equal("4 template tags ({% … %}) were left as text in Login, Profile, Cart and 1 more: replace them with a value or a {{variable}}.", Assert.Single(result.Warnings, warning => warning.Contains("template tag", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ bodies

    [Fact]
    public void AJsonBodyIsJson()
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = "application/json", ["text"] = "{\"a\":1}" })));
        Assert.Equal((BodyMode.Json, "{\"a\":1}"), (imported.BodyMode, imported.Body));
    }

    [Fact]
    public void AGraphQLBodyIsItsJsonText()
    {
        const string text = "{\"query\":\"{ orders { id } }\",\"variables\":{\"first\":2}}";
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = "application/graphql", ["text"] = text })));
        Assert.Equal((BodyMode.Json, text), (imported.BodyMode, imported.Body));
    }

    [Theory]
    [InlineData("application/xml", BodyMode.Xml)]
    [InlineData("text/plain", BodyMode.Text)]
    [InlineData("text/yaml", BodyMode.Text)]
    [InlineData(null, BodyMode.Text)]
    public void OtherTextBodiesGetTheirKind(string? mime, BodyMode mode)
    {
        var body = new JsonObject { ["text"] = "<a/>" };
        if (mime is not null) body["mimeType"] = mime;
        Assert.Equal(mode, Only(Import(Workspace(), Request("req_1", "wrk_1", "R", body: body))).BodyMode);
    }

    [Fact]
    public void AnEmptyBodyIsNone()
    {
        Assert.Equal(BodyMode.None, Only(Import(Workspace(), Request("req_1", "wrk_1", "R"))).BodyMode);
    }

    [Fact]
    public void FormParametersKeepDisabledRowsAndDropTheContentTypeHeader()
    {
        var body = new JsonObject { ["mimeType"] = "application/x-www-form-urlencoded", ["params"] = Rows(("name", "Ada", false), ("old", "x", true)) };
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: body, headers: Rows(("Content-Type", "application/x-www-form-urlencoded", false)))));
        Assert.Equal(BodyMode.FormUrlEncoded, imported.BodyMode);
        Assert.Equal(["name=Ada:True", "old=x:False"], imported.Form.Select(row => $"{row.Key}={row.Value}:{row.Enabled}"));
        Assert.Empty(imported.Headers);
    }

    [Fact]
    public void MultipartFileRowsKeepTheirPath()
    {
        var parameters = new JsonArray(
            new JsonObject { ["name"] = "title", ["value"] = "Holiday" },
            new JsonObject { ["name"] = "photo", ["type"] = "file", ["fileName"] = "C:\\Pictures\\beach.png" });
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = "multipart/form-data", ["params"] = parameters })));
        Assert.Equal(BodyMode.Multipart, imported.BodyMode);
        Assert.Equal(["title=Holiday:False", "photo=C:\\Pictures\\beach.png:True"], imported.Form.Select(row => $"{row.Key}={row.Value}:{row.IsFile}"));
    }

    [Fact]
    public void AFileBodyKeepsItsPath()
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "PUT", body: new JsonObject { ["mimeType"] = "application/octet-stream", ["fileName"] = "C:\\data\\blob.bin" })));
        Assert.Equal((BodyMode.File, "C:\\data\\blob.bin"), (imported.BodyMode, imported.BodyFilePath));
    }

    // ------------------------------------------------------------------ sign-in

    [Fact]
    public void BearerSignInIsMappedAsPostmansIs()
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", auth: new JsonObject { ["type"] = "bearer", ["token"] = "{{ _.token }}", ["prefix"] = "" })));
        Assert.Equal((AuthKind.Bearer, "{{token}}"), (imported.Auth.Kind, imported.Auth.Token));
    }

    [Fact]
    public void ATypedInCredentialGoesWhereSignInCredentialsAreProtectedAndLeftOutOfExports()
    {
        var password = TestSecrets.Make("pw");
        var result = Import(Workspace(), Request("req_1", "wrk_1", "R", auth: new JsonObject { ["type"] = "basic", ["username"] = "ada", ["password"] = password }));
        var imported = Only(result);
        Assert.Equal((AuthKind.Basic, "ada", password), (imported.Auth.Kind, imported.Auth.UserName, imported.Auth.Password));
        Assert.DoesNotContain(password, ApiImporter.Export(result.Collection!, null), StringComparison.Ordinal);
        Assert.DoesNotContain(password, string.Join("\n", result.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("header", ApiKeyLocation.Header)]
    [InlineData("queryParams", ApiKeyLocation.Query)]
    [InlineData(null, ApiKeyLocation.Header)]
    public void ApiKeySignInKeepsItsPlace(string? addTo, ApiKeyLocation location)
    {
        var auth = new JsonObject { ["type"] = "apikey", ["key"] = "X-Key", ["value"] = "{{ _.key }}" };
        if (addTo is not null) auth["addTo"] = addTo;
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", auth: auth)));
        Assert.Equal((AuthKind.ApiKey, "X-Key", "{{key}}", location), (imported.Auth.Kind, imported.Auth.KeyName, imported.Auth.KeyValue, imported.Auth.KeyLocation));
    }

    [Fact]
    public void AnApiKeyInACookieIsNamedInAWarning()
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "Cookie key", auth: new JsonObject { ["type"] = "apikey", ["key"] = "k", ["value"] = "v", ["addTo"] = "cookie" }));
        Assert.Equal(AuthKind.None, Only(result).Auth.Kind);
        Assert.Contains(result.Warnings, warning => warning.Contains("API key in a cookie (Cookie key)", StringComparison.Ordinal));
    }

    [Fact]
    public void OAuth2ClientCredentialsBecomeOAuth2()
    {
        var auth = new JsonObject
        {
            ["type"] = "oauth2", ["grantType"] = "client_credentials", ["accessTokenUrl"] = "https://login.example.com/token", ["clientId"] = "shop-app",
            ["clientSecret"] = "{{ _.clientSecret }}", ["scope"] = "orders.read", ["credentialsInBody"] = true,
        };
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", auth: auth)));
        Assert.Equal(AuthKind.OAuth2, imported.Auth.Kind);
        var settings = imported.Auth.OAuth!;
        Assert.Equal((OAuthGrant.ClientCredentials, "https://login.example.com/token", "shop-app", "{{clientSecret}}", "orders.read", OAuthClientAuthentication.Body),
            (settings.Grant, settings.TokenUrl, settings.ClientId, settings.ClientSecret, settings.Scopes, settings.ClientAuthentication));
    }

    [Fact]
    public void OAuth2AuthorizationCodeKeepsALoopbackRedirect()
    {
        var auth = new JsonObject { ["type"] = "oauth2", ["grantType"] = "authorization_code", ["accessTokenUrl"] = "https://login.example.com/token", ["authorizationUrl"] = "https://login.example.com/authorize", ["redirectUrl"] = "http://localhost:7777/cb" };
        var settings = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", auth: auth))).Auth.OAuth!;
        Assert.Equal((OAuthGrant.AuthorizationCode, "https://login.example.com/authorize", "http://localhost:7777/cb"), (settings.Grant, settings.AuthorizationUrl, settings.RedirectUri));
    }

    [Fact]
    public void OAuth2ImplicitBecomesABearerTokenToFillIn()
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "Implicit", auth: new JsonObject { ["type"] = "oauth2", ["grantType"] = "implicit", ["authorizationUrl"] = "https://login.example.com/authorize" }));
        Assert.Equal((AuthKind.Bearer, ""), (Only(result).Auth.Kind, Only(result).Auth.Token));
        Assert.Contains(result.Warnings, warning => warning.Contains("OAuth 2.0 implicit (Implicit)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("digest")]
    [InlineData("ntlm")]
    [InlineData("hawk")]
    [InlineData("iam")]
    public void OtherSignInKindsAreNamedInAWarning(string type)
    {
        var result = Import(Workspace(), Request("req_1", "wrk_1", "Odd", auth: new JsonObject { ["type"] = type, ["username"] = "u" }));
        Assert.Equal(AuthKind.None, Only(result).Auth.Kind);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("Sign-in that has no counterpart here: " + type + " (Odd)", StringComparison.Ordinal));
    }

    [Fact]
    public void NoSignInInheritsAndDisabledSignInIsNone()
    {
        var result = Import(Workspace(),
            Request("req_1", "wrk_1", "Plain", sort: 1),
            Request("req_2", "wrk_1", "Off", sort: 2, auth: new JsonObject { ["type"] = "bearer", ["token"] = "{{t}}", ["disabled"] = true }),
            Request("req_3", "wrk_1", "None", sort: 3, auth: new JsonObject { ["type"] = "none" }));
        Assert.Equal([AuthKind.Inherit, AuthKind.None, AuthKind.None], result.Collection!.Requests.Select(request => request.Auth.Kind));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith("Sign-in", StringComparison.Ordinal));
    }

    [Fact]
    public void RequestsThatInheritGetTheirFoldersSignIn()
    {
        var folder = Folder("fld_1", "wrk_1", "Secure");
        folder["authentication"] = new JsonObject { ["type"] = "bearer", ["token"] = "{{ _.token }}" };
        var result = Import(Workspace(), folder, Request("req_1", "fld_1", "Inherits", sort: 1), Request("req_2", "fld_1", "Own", sort: 2, auth: new JsonObject { ["type"] = "none" }));
        var requests = result.Collection!.Folders[0].Requests;
        Assert.Equal((AuthKind.Bearer, "{{token}}"), (requests[0].Auth.Kind, requests[0].Auth.Token));
        Assert.Equal(AuthKind.None, requests[1].Auth.Kind);
    }

    [Fact]
    public void ACredentialTypedIntoAHeaderOrParameterBecomesAnEmptySecretVariable()
    {
        var (key, token) = (TestSecrets.Make("key"), TestSecrets.Make("token"));
        var result = Import(Workspace(), Request("req_1", "wrk_1", "R",
            headers: Rows(("X-Api-Key", key, false), ("Authorization", "Bearer {{ _.token }}", false)),
            parameters: Rows(("access_token", token, false))));
        var imported = Only(result);
        Assert.Equal(["X-Api-Key={{xApiKey}}", "Authorization=Bearer {{token}}"], imported.Headers.Select(row => $"{row.Key}={row.Value}"));
        Assert.Equal("{{accessToken}}", imported.Query[0].Value);
        Assert.Equal(["accessToken", "xApiKey"], result.Collection!.Variables.Where(row => row.Secret && row.Value.Length == 0).Select(row => row.Key));
        Assert.DoesNotContain(key, Everything(result), StringComparison.Ordinal);
        Assert.DoesNotContain(token, Everything(result), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ environments

    [Fact]
    public void TheBaseEnvironmentBecomesCollectionVariablesFlattened()
    {
        var data = new JsonObject
        {
            ["baseUrl"] = "https://shop.example.com",
            ["api"] = new JsonObject { ["version"] = "v2", ["limits"] = new JsonObject { ["page"] = 50 } },
            ["retry"] = 3, ["verbose"] = true, ["regions"] = new JsonArray("eu", "us"), ["host"] = "{{ _.baseUrl }}",
        };
        var result = Import(Workspace(), Environment("env_base", "wrk_1", "Base Environment", data), Request("req_1", "wrk_1", "R"));
        Assert.Equal(["baseUrl=https://shop.example.com", "api.version=v2", "api.limits.page=50", "retry=3", "verbose=true", "regions=[\"eu\",\"us\"]", "host={{baseUrl}}"],
            result.Collection!.Variables.Select(row => $"{row.Key}={row.Value}"));
    }

    [Fact]
    public void AVariableNamedLikeACredentialIsSecret()
    {
        var result = Import(Workspace(), Environment("env_base", "wrk_1", "Base", new JsonObject { ["authToken"] = "{{x}}", ["page"] = "1" }), Request("req_1", "wrk_1", "R"));
        Assert.Equal(["authToken:True", "page:False"], result.Collection!.Variables.Select(row => $"{row.Key}:{row.Secret}"));
    }

    [Fact]
    public void SubEnvironmentsAreNamedInAWarning()
    {
        var result = Import(Workspace(),
            Environment("env_base", "wrk_1", "Base", new JsonObject { ["a"] = "1" }),
            Environment("env_1", "env_base", "Staging", new JsonObject { ["a"] = "2" }),
            Environment("env_2", "env_base", "Production", new JsonObject { ["a"] = "3" }),
            Request("req_1", "wrk_1", "R"));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("The environments \u201CStaging\u201D, \u201CProduction\u201D were not imported", StringComparison.Ordinal));
        Assert.Equal("1", Assert.Single(result.Collection!.Variables).Value);
    }

    [Fact]
    public void AnExportOfOnlyEnvironmentsGivesAnEnvironment()
    {
        var result = Import(Workspace(),
            Environment("env_base", "wrk_1", "Base", new JsonObject { ["baseUrl"] = "https://shop.example.com", ["a"] = "1" }),
            Environment("env_1", "env_base", "Staging", new JsonObject { ["a"] = "2", ["secretKey"] = "{{y}}" }, isPrivate: true));
        Assert.Null(result.Collection);
        Assert.Equal("Insomnia environment", result.Format);
        var environment = result.Environment!;
        Assert.Equal("Staging", environment.Name);
        Assert.Equal(["a=2:True", "secretKey={{y}}:True", "baseUrl=https://shop.example.com:False"], environment.Variables.Select(row => $"{row.Key}={row.Value}:{row.Secret}"));
    }

    [Fact]
    public void FolderVariablesAreAddedWhereTheNameIsFree()
    {
        var folder = Folder("fld_1", "wrk_1", "F");
        folder["environment"] = new JsonObject { ["a"] = "folder", ["b"] = "folder" };
        var result = Import(Workspace(), Environment("env_base", "wrk_1", "Base", new JsonObject { ["a"] = "base" }), folder, Request("req_1", "fld_1", "R"));
        Assert.Equal(["a=base", "b=folder"], result.Collection!.Variables.Select(row => $"{row.Key}={row.Value}"));
        Assert.Contains(result.Warnings, warning => warning.StartsWith("The variables of 1 folder", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ workspaces and formats

    [Fact]
    public void TheFirstWorkspaceWithRequestsIsImportedAndTheOthersAreNamed()
    {
        var result = Import(Workspace("wrk_1", "Design only"), Workspace("wrk_2", "Orders"), Workspace("wrk_3", "Billing"),
            Request("req_1", "wrk_2", "List"), Request("req_2", "wrk_3", "Pay"));
        Assert.Equal("Orders", result.Collection!.Name);
        Assert.Equal("List", Only(result).Name);
        Assert.Contains("The export holds several workspaces; only \u201COrders\u201D was imported. Skipped: \u201CDesign only\u201D, \u201CBilling\u201D.", result.Warnings);
    }

    [Fact]
    public void AnExportWithoutAWorkspaceTakesWhatIsAtTheTop()
    {
        var result = ApiImporter.Import(Export(Request("req_1", "missing", "Orphan")), "C:/exports/old-export.json");
        Assert.Equal("old-export", result.Collection!.Name);
        Assert.Equal("Orphan", Only(result).Name);
    }

    [Fact]
    public void AnExportWithNothingInItSaysSo()
    {
        var result = Import(Workspace());
        Assert.Empty(result.Collection!.AllRequests());
        Assert.Contains("The export holds no requests.", result.Warnings);
    }

    [Fact]
    public void FormatFiveYamlIsRefusedWithWhatToDo()
    {
        const string yaml = """
            type: collection.insomnia.rest/5.0
            name: Shop API
            meta:
              id: wrk_1
            collection:
              - name: List
                url: https://shop.example.com/orders
                method: GET
            """;
        var exception = Assert.Throws<FormatException>(() => ApiImporter.Import(yaml, "shop.yaml"));
        Assert.Contains("Insomnia v5", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Insomnia v4 (JSON)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherExportFormatIsRefusedWithWhatToDo()
    {
        var text = new JsonObject { ["_type"] = "export", ["__export_format"] = 3, ["resources"] = new JsonArray() }.ToJsonString();
        var exception = Assert.Throws<FormatException>(() => ApiImporter.Import(text, "old.json"));
        Assert.Contains("format 3", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Insomnia v4 (JSON)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExportWithoutResourcesIsNotTakenForInsomnia()
    {
        var exception = Assert.Throws<FormatException>(() => ApiImporter.Import("{ \"_type\": \"export\", \"__export_format\": 4 }", "x.json"));
        Assert.StartsWith("This is not an OpenAPI", exception.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ review follow-ups

    [Theory]
    [InlineData("text/yaml", "text/yaml")]
    [InlineData("application/vnd.api+json", "application/vnd.api+json")]
    [InlineData("text/xml", "text/xml")]
    [InlineData("application/x-yaml; charset=utf-8", "application/x-yaml; charset=utf-8")]
    [InlineData("application/json", null)]
    [InlineData("application/json; charset=utf-8", null)]
    [InlineData("application/xml", null)]
    [InlineData("text/plain", null)]
    [InlineData("application/graphql", null)]
    public void ABodysMimeTypeIsKeptWhenItsBodyKindWouldSendAnother(string mime, string? header)
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = mime, ["text"] = "{}" })));
        Assert.Equal(header, imported.Headers.SingleOrDefault(row => row.Key == "Content-Type")?.Value);
    }

    [Fact]
    public void AContentTypeHeaderTypedInIsKeptInsteadOfTheBodysMimeType()
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = "text/yaml", ["text"] = "a: 1" },
            headers: Rows(("content-type", "application/yaml", false)))));
        Assert.Equal(["content-type=application/yaml"], imported.Headers.Select(row => $"{row.Key}={row.Value}"));
    }

    [Fact]
    public void ADisabledContentTypeHeaderDoesNotHideTheBodysMimeType()
    {
        var imported = Only(Import(Workspace(), Request("req_1", "wrk_1", "R", method: "POST", body: new JsonObject { ["mimeType"] = "text/yaml", ["text"] = "a: 1" },
            headers: Rows(("Content-Type", "text/plain", true)))));
        Assert.Equal(["Content-Type=text/plain:False", "Content-Type=text/yaml:True"], imported.Headers.Select(row => $"{row.Key}={row.Value}:{row.Enabled}"));
    }
}
