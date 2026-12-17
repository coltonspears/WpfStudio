using System.Text.Json.Nodes;
using WpfStudio.Api.Export;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

public sealed class CurlImportTests
{
    [Fact]
    public void ABrowsersCopyAsCurlForBashComesAcross()
    {
        const string command = """
            curl 'https://api.example.com/v1/items?limit=5&q=a%20b' \
              -H 'accept: application/json' \
              -H $'x-note: it\'s\ttabbed' \
              -b 'session=abc; theme=dark' \
              --data-raw '{"name":"Rex","tags":["a"]}' \
              --compressed -k
            """;
        var (request, warnings) = CurlImporter.Parse(command);
        Assert.Empty(warnings);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://api.example.com/v1/items", request.Url);
        Assert.Equal([("limit", "5"), ("q", "a%20b")], request.Query.Select(row => (row.Key, row.Value)));
        Assert.Equal(BodyMode.Json, request.BodyMode);
        Assert.Equal("""{"name":"Rex","tags":["a"]}""", request.Body);
        Assert.Contains(request.Headers, header => header.Key == "x-note" && header.Value == "it's\ttabbed");
        Assert.Contains(request.Headers, header => header.Key == "Cookie" && header.Value == "session=abc; theme=dark");
        Assert.False(request.Settings.VerifyCertificates);
        Assert.False(request.Settings.FollowRedirects);
        Assert.Equal("POST items", request.Name);
    }

    [Fact]
    public void CmdAndPowerShellContinuationsAndQuotesAreRead()
    {
        var cmd = CurlImporter.Parse("curl ^\"https://example.com/a^\" ^\n  -X PUT ^\n  -H ^\"Content-Type: application/json^\" ^\n  --data-raw ^\"{^\\^\"a^\\^\":1}^\"").Request;
        Assert.Equal("PUT", cmd.Method);
        Assert.Equal("https://example.com/a", cmd.Url);
        Assert.Equal(BodyMode.Json, cmd.BodyMode);
        Assert.Equal("""{"a":1}""", cmd.Body);
        Assert.DoesNotContain(cmd.Headers, header => header.Key == "Content-Type");

        var powershell = CurlImporter.Parse("curl.exe `\n  -X DELETE `\n  -H \"X-Id: `\"7`\"\" `\n  'https://example.com/a?x=1'").Request;
        Assert.Equal("DELETE", powershell.Method);
        Assert.Equal("https://example.com/a", powershell.Url);
        Assert.Equal("\"7\"", powershell.Headers.Single().Value);
    }

    [Fact]
    public void DataFormsUsersAndFlagsMapToTheRequest()
    {
        var form = CurlImporter.Parse("curl -sSL -u 'ann:p@ss:word' -d 'a=1' --data 'b=x+y' --data-urlencode 'c=d e' https://example.com/f").Request;
        Assert.Equal(BodyMode.FormUrlEncoded, form.BodyMode);
        Assert.Equal([("a", "1"), ("b", "x y"), ("c", "d e")], form.Form.Select(row => (row.Key, row.Value)));
        Assert.Equal(AuthKind.Basic, form.Auth.Kind);
        Assert.Equal("ann", form.Auth.UserName);
        Assert.Equal("p@ss:word", form.Auth.Password);
        Assert.True(form.Settings.FollowRedirects);

        var get = CurlImporter.Parse("curl -G https://example.com/s -d q=cats --data-urlencode 'tag=a&b'").Request;
        Assert.Equal("GET", get.Method);
        Assert.Equal([("q", "cats"), ("tag", "a%26b")], get.Query.Select(row => (row.Key, row.Value)));

        var json = CurlImporter.Parse("curl --json '{\"a\":1}' https://example.com/j").Request;
        Assert.Equal(BodyMode.Json, json.BodyMode);
        Assert.Contains(json.Headers, header => header.Key == "Accept" && header.Value == "application/json");

        var multipart = CurlImporter.Parse("curl -F 'file=@\"/tmp/my pic.png\";type=image/png' -F 'name=Rex' --form-string 'bio=@not-a-file' https://example.com/u").Request;
        Assert.Equal(BodyMode.Multipart, multipart.BodyMode);
        Assert.Equal([("file", "/tmp/my pic.png", true), ("name", "Rex", false), ("bio", "@not-a-file", false)], multipart.Form.Select(row => (row.Key, row.Value, row.IsFile)));

        var file = CurlImporter.Parse("curl -XPOST -H'Content-Type: application/xml' --data-binary @body.xml http://example.com/x").Request;
        Assert.Equal(BodyMode.File, file.BodyMode);
        Assert.Equal("body.xml", file.BodyFilePath);
        Assert.Equal("POST", file.Method);

        var head = CurlImporter.Parse("curl -I example.com --max-time 2.5 --retry 3 --frobnicate").Request;
        Assert.Equal("HEAD", head.Method);
        Assert.Equal("http://example.com", head.Url);
        Assert.Equal(3, head.Settings.TimeoutSeconds);
        Assert.Contains("--frobnicate", Assert.Single(CurlImporter.Parse("curl example.com --frobnicate").Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wget https://example.com")]
    [InlineData("curl -H 'x: y'")]
    [InlineData("curl 'https://example.com")]
    [InlineData("curl -H")]
    public void WhatIsNotACompleteCurlCommandIsRefused(string text) => Assert.Throws<FormatException>(() => CurlImporter.Parse(text));

    [Fact]
    public void ShellSyntaxStaysTextAndHugeInputIsRefused()
    {
        var request = CurlImporter.Parse("curl \"https://example.com/$(whoami)\" -H \"X: `id`\"").Request;
        Assert.Equal("https://example.com/$(whoami)", request.Url);
        Assert.Equal("`id`", request.Headers.Single().Value);
        Assert.True(CurlImporter.LooksLikeCurl("  curl https://x"));
        Assert.False(CurlImporter.LooksLikeCurl("curly https://x"));
        Assert.Throws<FormatException>(() => CurlImporter.Parse("curl " + new string('a', CurlImporter.MaxCharacters)));
    }
}

public sealed class HttpFileTests
{
    private const string File = """
        @baseUrl = https://localhost:5001
        @user = ann

        ### Log in
        # @name login
        POST {{baseUrl}}/login HTTP/1.1
        Content-Type: application/json

        { "user": "{{user}}" }

        ###
        // @name items
        GET {{baseUrl}}/items
            ?page=2
            &size=10
        Authorization: Bearer {{login.response.body.$.token}}
        X-Trace: {{login.response.headers.X-Trace}}

        ### Upload
        # @no-redirect
        PUT {{baseUrl}}/files/{id}
        Content-Type: application/octet-stream

        < ./data.bin

        ### Search
        POST {{baseUrl}}/graphql
        X-REQUEST-TYPE: GraphQL

        query Pets($first: Int) { pets(first: $first) { name } }

        { "first": 3 }

        ### Form
        POST {{baseUrl}}/form
        Content-Type: application/x-www-form-urlencoded

        a=1
        &b=x%20y
        """;

    [Fact]
    public void RequestsVariablesNamesBodiesAndResponseReferencesAreRead()
    {
        var (collection, warnings) = HttpFile.Import(File, @"C:\work\api.http");
        Assert.Equal("api", collection.Name);
        Assert.Equal(".http file", collection.Source!.Format);
        Assert.Equal([("baseUrl", "https://localhost:5001"), ("user", "ann")], collection.Variables.Select(variable => (variable.Key, variable.Value)));
        Assert.Equal(["login", "items", "Upload", "Search", "Form"], collection.Requests.Select(request => request.Name));

        var login = collection.Requests[0];
        Assert.Equal("POST", login.Method);
        Assert.Equal("{{baseUrl}}/login", login.Url);
        Assert.Equal(BodyMode.Json, login.BodyMode);
        Assert.Equal("""{ "user": "{{user}}" }""", login.Body);
        Assert.Empty(login.Headers);
        var captures = login.Captures.ToDictionary(capture => capture.Variable);
        Assert.Equal(CaptureSource.JsonValue, captures["login.response.body.$.token"].Source);
        Assert.Equal("$.token", captures["login.response.body.$.token"].Expression);
        Assert.Equal(CaptureSource.Header, captures["login.response.headers.X-Trace"].Source);

        var items = collection.Requests[1];
        Assert.Equal([("page", "2"), ("size", "10")], items.Query.Select(row => (row.Key, row.Value)));
        Assert.Equal("Bearer {{login.response.body.$.token}}", items.Headers[0].Value);

        var upload = collection.Requests[2];
        Assert.False(upload.Settings.FollowRedirects);
        Assert.Equal(BodyMode.File, upload.BodyMode);
        Assert.Equal("./data.bin", upload.BodyFilePath);
        Assert.Equal(["id"], upload.PathParameters.Select(row => row.Key));
        Assert.Contains(warnings, warning => warning.Contains("data.bin", StringComparison.Ordinal));

        var search = collection.Requests[3];
        Assert.Equal(BodyMode.GraphQL, search.BodyMode);
        Assert.Equal("query Pets($first: Int) { pets(first: $first) { name } }", search.Body);
        Assert.Equal("""{ "first": 3 }""", search.GraphQLVariables);
        Assert.Empty(search.Headers);

        var form = collection.Requests[4];
        Assert.Equal(BodyMode.FormUrlEncoded, form.BodyMode);
        Assert.Equal([("a", "1"), ("b", "x y")], form.Form.Select(row => (row.Key, row.Value)));
    }

    [Fact]
    public void TheImporterRecognizesHttpFilesByTheirExtension()
    {
        var result = ApiImporter.Import("GET https://example.com/a", "/tmp/x.rest");
        Assert.Equal(".rest file", result.Format);
        Assert.Throws<FormatException>(() => HttpFile.Import("# only a comment\n@a = 1\n", "x.http"));
    }

    [Fact]
    public void ACollectionIsWrittenAsAnHttpFileWithoutItsCredentialsAndReadsBack()
    {
        var (secret, password) = (TestSecrets.Make("secret"), TestSecrets.Make("password"));
        var collection = new ApiCollection
        {
            Name = "Shop",
            Variables = [new("baseUrl", "https://shop"), new("apiKey", secret) { Secret = true }],
            Auth = new ApiAuth { Kind = AuthKind.Basic, UserName = "ann", Password = password },
            Folders = [new ApiFolder { Name = "Pets", Requests = [new ApiRequest { Name = "Find pet", Url = "{{baseUrl}}/pets/{id}", PathParameters = [new("id", "7")], Query = [new("full", "true")], Auth = new ApiAuth { Kind = AuthKind.Inherit } }] }],
            Requests =
            [
                new ApiRequest
                {
                    Name = "Create", Method = "POST", Url = "{{baseUrl}}/pets", BodyMode = BodyMode.Json, Body = "{\n  \"name\": \"Rex\"\n}\n### not a separator",
                    Auth = new ApiAuth { Kind = AuthKind.ApiKey, KeyName = "X-Key", KeyValue = "{{apiKey}}" },
                    Captures = [new ResponseCapture { Variable = "petId", Expression = "$.id" }],
                },
                new ApiRequest { Name = "Query", Method = "POST", Url = "{{baseUrl}}/graphql", BodyMode = BodyMode.GraphQL, Body = "{ pets { name } }", GraphQLVariables = """{"a":1}""", Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = password } },
            ],
        };
        var text = HttpFile.Export(collection);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(password, text, StringComparison.Ordinal);
        Assert.Contains("@apiKey = \n", text, StringComparison.Ordinal);
        Assert.Contains("### Pets / Find pet\n# @name Findpet\nGET {{baseUrl}}/pets/7?full=true\nAuthorization: Basic ann:{{password}}\n", text, StringComparison.Ordinal);
        Assert.Contains("X-Key: {{apiKey}}", text, StringComparison.Ordinal);
        Assert.Contains("Authorization: Bearer {{token}}", text, StringComparison.Ordinal);
        Assert.Contains("# Captures petId from json value $.id in WpfStudio.", text, StringComparison.Ordinal);

        var (back, _) = HttpFile.Import(text, "shop.http");
        Assert.Equal(["Find pet", "Create", "Query"], back.Requests.Select(request => request.Name));
        Assert.Equal("{\n  \"name\": \"Rex\"\n}\n ### not a separator", back.Requests[1].Body);
        Assert.Equal(BodyMode.GraphQL, back.Requests[2].BodyMode);
        Assert.Equal("""{"a":1}""", back.Requests[2].GraphQLVariables);

        var folderOnly = HttpFile.Export(collection, collection.Folders[0]);
        Assert.Contains("### Find pet", folderOnly, StringComparison.Ordinal);
        Assert.DoesNotContain("Create", folderOnly, StringComparison.Ordinal);
    }
}

public sealed class PostmanTests
{
    private const string Script = """
        // A comment with pm.response.to.have.status(500) in it is not a test
        pm.test("Status code is 200", function () {
            pm.response.to.have.status(200);
        });
        pm.test("Fast", () => pm.expect(pm.response.responseTime).to.be.below(800));
        pm.test("Has JSON", function () { pm.response.to.have.header('Content-Type'); });
        const json = pm.response.json();
        pm.test("Name", function () {
            pm.expect(json.data[0]["full name"]).to.eql("Ann Lee");
            pm.expect(json.data).to.have.lengthOf(2);
            pm.expect(json.total).to.be.a('number');
        });
        pm.environment.set("accessToken", json.auth.token);
        pm.collectionVariables.set("next", pm.response.headers.get("Location"));
        pm.test("Anything else", function () { pm.expect(someFunction()).to.be.true; });
        console.log("not a check");
        """;

    [Fact]
    public void TheCommonLinesOfATestScriptBecomeTestsAndCaptures()
    {
        var request = new ApiRequest();
        var outcome = PostmanScripts.Read(Script, request);
        Assert.Equal(7, outcome.Total);
        Assert.Equal(6, outcome.Recognized);
        Assert.Equal(
            ["Status equals 200", "Response time is below 800 ms", "Header Content-Type exists", "JSON value $.data[0]['full name'] equals Ann Lee", "JSON value $.data has length 2", "JSON value $.total has type number"],
            request.Tests.Select(ResponseTestRules.Describe));
        Assert.Equal([("accessToken", CaptureSource.JsonValue, "$.auth.token", true), ("next", CaptureSource.Header, "Location", false)],
            request.Captures.Select(capture => (capture.Variable, capture.Source, capture.Expression, capture.Secret)));
    }

    [Fact]
    public void TestsAndCapturesBecomeAPostmanScriptThatReadsBackTheSame()
    {
        var request = new ApiRequest
        {
            Tests =
            [
                new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.OneOf, Expected = "200, 201" },
                new ResponseTest { Subject = TestSubject.Header, Target = "Content-Type", Operator = TestOperator.Equals, Expected = "application/json" },
                new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "\"ok\"" },
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.items[0].id", Operator = TestOperator.Equals, Expected = "7" },
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.name", Operator = TestOperator.Equals, Expected = "Rex" },
                new ResponseTest { Subject = TestSubject.JsonValue, Target = "$..id", Operator = TestOperator.Exists },
            ],
            Captures = [new ResponseCapture { Variable = "id", Expression = "$.items[0].id" }, new ResponseCapture { Variable = "code", Source = CaptureSource.Status }],
        };
        var lines = PostmanScripts.Write(request);
        Assert.Contains("    pm.expect(pm.response.code).to.be.oneOf([200, 201]);", lines);
        Assert.Contains("    pm.expect(json.items[0].id).to.eql(7);", lines);
        Assert.Contains("    pm.expect(json.name).to.eql(\"Rex\");", lines);
        Assert.Contains("// Not converted from WpfStudio: JSON value $..id exists", lines);
        Assert.Contains("pm.collectionVariables.set(\"code\", pm.response.code);", lines);

        var back = new ApiRequest();
        PostmanScripts.Read(string.Join("\n", lines), back);
        Assert.Equal(request.Tests.Take(5).Select(ResponseTestRules.Describe), back.Tests.Select(ResponseTestRules.Describe));
        Assert.Equal(["id", "code"], back.Captures.Select(capture => capture.Variable));
    }

    [Fact]
    public void ACollectionGoesToPostmanAndBackWithoutItsCredentials()
    {
        var (secret, client) = (TestSecrets.Make("secret"), TestSecrets.Make("client"));
        var collection = new ApiCollection
        {
            Name = "Shop", Description = "Pets",
            Variables = [new("baseUrl", "https://shop"), new("key", secret) { Secret = true }],
            Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { TokenUrl = "https://id/token", ClientId = "app", ClientSecret = client, Token = new OAuthToken { AccessToken = secret } } },
            Folders = [new ApiFolder { Name = "Pets", Requests = [new ApiRequest { Name = "Get", Url = "{{baseUrl}}/pets/{id}", PathParameters = [new("id", "1")], Auth = new ApiAuth { Kind = AuthKind.Inherit }, Tests = [new ResponseTest { Expected = "200" }] }] }],
            Requests =
            [
                new ApiRequest { Name = "Search", Method = "POST", Url = "{{baseUrl}}/graphql", BodyMode = BodyMode.GraphQL, Body = "{ a }", GraphQLVariables = "{}", Auth = new ApiAuth { Kind = AuthKind.Inherit } },
                new ApiRequest { Name = "Upload", Method = "POST", Url = "{{baseUrl}}/u", BodyMode = BodyMode.Multipart, Form = [new("file", "/tmp/a.png") { IsFile = true }, new("note", "hi")], Auth = new ApiAuth { Kind = AuthKind.None }, Settings = new RequestSettings { FollowRedirects = false } },
            ],
        };
        var json = PostmanExporter.Export(collection);
        Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        Assert.DoesNotContain(client, json, StringComparison.Ordinal);
        var document = JsonNode.Parse(json)!;
        Assert.Equal(PostmanExporter.Schema, document["info"]!["schema"]!.GetValue<string>());
        Assert.Equal("{{baseUrl}}/pets/:id", document["item"]![0]!["item"]![0]!["request"]!["url"]!["raw"]!.GetValue<string>());
        Assert.False(document["item"]![2]!["protocolProfileBehavior"]!["followRedirects"]!.GetValue<bool>());

        var result = ApiImporter.Import(json, "shop.postman_collection.json");
        var back = result.Collection!;
        Assert.Equal("Shop", back.Name);
        Assert.Equal(AuthKind.OAuth2, back.Auth.Kind);
        Assert.Equal("https://id/token", back.Auth.OAuth!.TokenUrl);
        Assert.Equal("", back.Auth.OAuth.ClientSecret);
        Assert.Null(back.Auth.OAuth.Token);
        Assert.Equal("", back.Variables.Single(variable => variable.Key == "key").Value);
        var get = back.Folders.Single().Requests.Single();
        Assert.Equal("Status equals 200", ResponseTestRules.Describe(get.Tests.Single()));
        Assert.Equal("1", get.PathParameters.Single().Value);
        Assert.Equal(BodyMode.GraphQL, back.Requests[0].BodyMode);
        Assert.Equal("{ a }", back.Requests[0].Body);
        Assert.Equal([("file", "/tmp/a.png", true), ("note", "hi", false)], back.Requests[1].Form.Select(row => (row.Key, row.Value, row.IsFile)));

        var folder = JsonNode.Parse(PostmanExporter.Export(collection, collection.Folders[0]))!;
        Assert.Equal("Shop / Pets", folder["info"]!["name"]!.GetValue<string>());
        Assert.Single(folder["item"]!.AsArray());
    }
}

public sealed class SnippetTests
{
    private static readonly ApiCollection Collection = new() { Variables = [new("baseUrl", "https://api.example.com"), new("token", "s3cr3t-token") { Secret = true }, new("name", "Rex")] };

    private static ApiRequest Request() => new()
    {
        Method = "POST", Url = "{{baseUrl}}/pets", Query = [new("tag", "a b"), new("x", "1")],
        Headers = [new("Accept", "application/json"), new("X-Note", "it's \"quoted\"")],
        BodyMode = BodyMode.Json, Body = "{\"name\":\"{{name}}\",\"age\":3}",
        Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = "{{token}}" },
    };

    [Fact]
    public void CredentialsAndSecretVariablesAreLeftOutUnlessAsked()
    {
        foreach (var (target, _) in RequestSnippets.Targets)
        {
            var safe = RequestSnippets.Generate(target, Request(), Collection, null);
            Assert.DoesNotContain("s3cr3t-token", safe, StringComparison.Ordinal);
            Assert.Contains("{{token}}", safe, StringComparison.Ordinal);
            Assert.Contains("Rex", safe, StringComparison.Ordinal);
            Assert.Contains("s3cr3t-token", RequestSnippets.Generate(target, Request(), Collection, null, includeSecrets: true), StringComparison.Ordinal);
        }
        var basic = new ApiRequest { Url = "https://x/?a=1", Auth = new ApiAuth { Kind = AuthKind.Basic, UserName = "ann", Password = "hunter2" } };
        Assert.Contains("-u 'ann:<password>'", RequestSnippets.Generate(SnippetTarget.CurlBash, basic, null, null), StringComparison.Ordinal);
        var key = new ApiRequest { Url = "https://x/", Auth = new ApiAuth { Kind = AuthKind.ApiKey, KeyLocation = ApiKeyLocation.Query, KeyName = "key", KeyValue = "hunter2" } };
        Assert.Contains("https://x/?key=API_KEY", RequestSnippets.Generate(SnippetTarget.Python, key, null, null), StringComparison.Ordinal);
        var oauth = new ApiRequest { Url = "https://x/", Auth = new ApiAuth { Kind = AuthKind.OAuth2, OAuth = new OAuthSettings { Token = new OAuthToken { AccessToken = "hunter2" } } } };
        Assert.Contains("Bearer <access token>", RequestSnippets.Generate(SnippetTarget.JavaScript, oauth, null, null), StringComparison.Ordinal);
    }

    [Fact]
    public void CurlForBash() => Same("""
        curl -X POST 'https://api.example.com/pets?tag=a%20b&x=1' \
          -H 'Accept: application/json' \
          -H 'X-Note: it'\''s "quoted"' \
          -H 'Authorization: Bearer {{token}}' \
          -H 'Content-Type: application/json' \
          --data-raw '{"name":"Rex","age":3}' \
          --location
        """, SnippetTarget.CurlBash);

    [Fact]
    public void CurlForCmd() => Same("""
        curl -X POST ^"https://api.example.com/pets?tag=a^%20b^&x=1^" ^
          -H ^"Accept: application/json^" ^
          -H ^"X-Note: it's \^"quoted\^"^" ^
          -H ^"Authorization: Bearer {{token}}^" ^
          -H ^"Content-Type: application/json^" ^
          --data-raw ^"{\^"name\^":\^"Rex\^",\^"age\^":3}^" ^
          --location
        """, SnippetTarget.CurlCmd);

    [Fact]
    public void PowerShell() => Same("""
        $request = @{
            Uri         = 'https://api.example.com/pets?tag=a%20b&x=1'
            Method      = 'Post'
            Headers     = @{
                'Accept' = 'application/json'
                'X-Note' = 'it''s "quoted"'
                'Authorization' = 'Bearer {{token}}'
            }
            ContentType = 'application/json'
            Body        = [Text.Encoding]::UTF8.GetBytes('{"name":"Rex","age":3}')
        }
        Invoke-RestMethod @request
        """, SnippetTarget.PowerShell);

    [Fact]
    public void CSharp() => Same(""""
        using System.Text;

        static async Task<string> SendAsync(HttpClient client, CancellationToken cancellationToken = default)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/pets?tag=a%20b&x=1");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            request.Headers.TryAddWithoutValidation("X-Note", "it's \"quoted\"");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer {{token}}");
            request.Content = new StringContent("""{"name":"Rex","age":3}""", Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        """", SnippetTarget.CSharp);

    [Fact]
    public void JavaScript() => Same("""
        const response = await fetch("https://api.example.com/pets?tag=a%20b&x=1", {
          method: "POST",
          headers: {
            "Accept": "application/json",
            "X-Note": "it's \"quoted\"",
            "Authorization": "Bearer {{token}}",
            "Content-Type": "application/json",
          },
          body: JSON.stringify({
            "name": "Rex",
            "age": 3
          }),
        });
        if (!response.ok) throw new Error(`HTTP ${response.status}`);
        console.log(await response.text());
        """, SnippetTarget.JavaScript);

    [Fact]
    public void Python() => Same("""
        import requests

        response = requests.post(
            "https://api.example.com/pets?tag=a%20b&x=1",
            headers={
                "Accept": "application/json",
                "X-Note": "it's \"quoted\"",
                "Authorization": "Bearer {{token}}",
            },
            json={
                "name": "Rex",
                "age": 3,
            },
            timeout=100,
        )
        print(response.status_code)
        print(response.text)
        """, SnippetTarget.Python);

    [Theory]
    [InlineData("{\"id\":9223372036854775807}")]
    [InlineData("{\"price\":0.12345678901234567890}")]
    [InlineData("[1e400]")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"list\":[{\"__proto__\":{\"admin\":true}}]}")]
    public void JavaScriptCarriesABodyItWouldChangeAsItsText(string body)
    {
        var snippet = WithBody(SnippetTarget.JavaScript, body);

        Assert.Contains("  body: " + Quoted(body) + ",\n", snippet, StringComparison.Ordinal);
        Assert.DoesNotContain("JSON.stringify", snippet, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"price\":0.12345678901234567890}")]
    [InlineData("[1e400]")]
    [InlineData("{\"a\":1,\"a\":2}")]
    public void PythonCarriesABodyItWouldChangeAsItsText(string body)
    {
        var snippet = WithBody(SnippetTarget.Python, body);

        // json=None is no body at all to requests, and json= would also have set the content type.
        Assert.Contains("    data=" + Quoted(body) + ".encode(\"utf-8\"),\n", snippet, StringComparison.Ordinal);
        Assert.Contains("\"Content-Type\": \"application/json\",", snippet, StringComparison.Ordinal);
        Assert.DoesNotContain("json=", snippet, StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyThatReadsBackTheSameStaysAnObject()
    {
        // Each of these is the same number once a double has held it: only how it is written differs.
        const string body = "{\"whole\":9007199254740991,\"price\":1.50,\"small\":1e-7,\"large\":2.5E+20,\"zero\":-0.0,\"none\":null}";

        Assert.Contains("body: JSON.stringify({", WithBody(SnippetTarget.JavaScript, body), StringComparison.Ordinal);
        Assert.Contains("json={", WithBody(SnippetTarget.Python, body), StringComparison.Ordinal);
        // Python keeps a whole number of any size.
        Assert.Contains("\"id\": 9223372036854775807000,", WithBody(SnippetTarget.Python, "{\"id\":9223372036854775807000}"), StringComparison.Ordinal);
    }

    private static string WithBody(SnippetTarget target, string body)
    {
        var request = Request();
        request.Body = body;
        return RequestSnippets.Generate(target, request, Collection, null).ReplaceLineEndings("\n");
    }

    private static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    // The expected text has this file's line endings, which a Windows checkout makes CRLF. Both sides are compared with LF.
    private static void Same(string expected, SnippetTarget target) =>
        Assert.Equal(expected.ReplaceLineEndings("\n"), RequestSnippets.Generate(target, Request(), Collection, null).ReplaceLineEndings("\n"));
}
