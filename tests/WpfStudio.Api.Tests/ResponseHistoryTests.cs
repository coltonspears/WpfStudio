using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.History;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;

namespace WpfStudio.Api.Tests;

/// <summary>What a request's response history keeps, for how long, what it leaves out, and how two responses compare.</summary>
public sealed class ResponseHistoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-api-history-" + Guid.NewGuid().ToString("N"));

    private static ApiResponse Response(string body, int status = 200, string mediaType = "application/json", params KeyValue[] headers) => new()
    {
        StatusCode = status,
        ReasonPhrase = status == 200 ? "OK" : "Error",
        HttpVersion = "HTTP/1.1",
        Body = Encoding.UTF8.GetBytes(body),
        Text = body,
        MediaType = mediaType,
        Headers = headers,
        ElapsedMilliseconds = 12,
    };

    private static ResponseRecord Entry(string body = "{}") => ResponseHistory.Record(Response(body), new ApiRequest { Url = "https://example.com/items" }, null, null);

    [Fact]
    public void AHistoryKeepsTheNewestTwentyAndEveryExample()
    {
        var file = new ResponseHistoryFile { RequestId = "r" };
        for (var i = 0; i < 5; i++) ResponseHistory.Add(file, Entry("{\"n\":" + i + "}"));
        Assert.True(ResponseHistory.Pin(file, file.Entries[^1].Id));
        for (var i = 5; i < 40; i++) ResponseHistory.Add(file, Entry("{\"n\":" + i + "}"));

        Assert.Equal(ResponseHistory.DefaultLimit + 1, file.Entries.Count);
        Assert.Equal("{\"n\":39}", file.Entries[0].Body);
        var example = Assert.Single(file.Entries, entry => entry.IsExample);
        Assert.Equal("{\"n\":0}", example.Body);
        Assert.Same(example, ResponseHistory.LatestExample(file));
    }

    [Fact]
    public void ExamplesAreBoundedAndAnUnpinnedOneIsTrimmedAgain()
    {
        var file = new ResponseHistoryFile { RequestId = "r" };
        for (var i = 0; i < ResponseHistory.MaxExamples + 1; i++) ResponseHistory.Add(file, Entry());
        foreach (var entry in file.Entries.Take(ResponseHistory.MaxExamples).ToList()) Assert.True(ResponseHistory.Pin(file, entry.Id));
        Assert.False(ResponseHistory.Pin(file, file.Entries[^1].Id));
        Assert.False(ResponseHistory.Pin(file, "missing"));

        Assert.True(ResponseHistory.Unpin(file, file.Entries[0].Id, limit: 0));
        Assert.Equal(ResponseHistory.MaxExamples - 1, file.Entries.Count);
        Assert.All(file.Entries, entry => Assert.True(entry.IsExample));
    }

    [Fact]
    public void TheRequestIsKeptWithItsCredentialsAndSecretVariablesLeftOut()
    {
        var collection = new ApiCollection { Variables = [new KeyValue("host", "api.example.com"), new KeyValue("apiKey", "s3cr3t-key") { Secret = true }] };
        var request = new ApiRequest
        {
            Method = "post",
            Url = "https://{{host}}/items",
            Query = [new KeyValue("key", "{{apiKey}}")],
            Headers = [new KeyValue("X-Trace", "abc"), new KeyValue("Authorization", "Bearer typed-token")],
            Auth = new ApiAuth { Kind = AuthKind.Basic, UserName = "ann", Password = "hunter2" },
            BodyMode = BodyMode.Json,
            Body = """{"key":"{{apiKey}}"}""",
        };
        var record = ResponseHistory.Record(Response("{}"), request, collection, null);

        Assert.Equal("POST", record.Request.Method);
        Assert.StartsWith("https://api.example.com/items?key=", record.Request.Url, StringComparison.Ordinal);
        var everything = JsonSerializer.Serialize(record, ApiJson.Options);
        Assert.DoesNotContain("s3cr3t-key", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("typed-token", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", everything, StringComparison.Ordinal);
        Assert.Contains(record.Request.Headers, header => header.Key == "Authorization" && header.Value == "Bearer <credential>");
        Assert.Contains("{{apiKey}}", record.Request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void CookiesAndSecretValuesInTheResponseAreHidden()
    {
        var response = Response("""{"access_token":"tok-123","user":"ann"}""", headers: [new KeyValue("Set-Cookie", "session=abc123; Path=/; HttpOnly"), new KeyValue("X-Auth-Token", "zzz"), new KeyValue("Content-Type", "application/json")]);
        var variables = new VariableResolver([new KeyValue("token", "tok-123") { Secret = true }]);
        var record = ResponseHistory.Record(response, new ApiRequest { Url = "https://example.com" }, null, null, variables.Redact);

        Assert.Equal("session=<hidden>; Path=/; HttpOnly", record.Headers.Single(header => header.Key == "Set-Cookie").Value);
        Assert.Equal("<hidden>", record.Headers.Single(header => header.Key == "X-Auth-Token").Value);
        Assert.Equal("application/json", record.Headers.Single(header => header.Key == "Content-Type").Value);
        Assert.DoesNotContain("tok-123", record.Body, StringComparison.Ordinal);
        Assert.Contains("{{token}}", record.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongBodyIsCutAndABinaryOneIsNotKept()
    {
        var longText = new string('x', ResponseHistory.MaxBodyCharacters + 10);
        var cut = ResponseHistory.Record(Response(longText, mediaType: "text/plain"), new ApiRequest { Url = "https://example.com" }, null, null);
        Assert.Equal(ResponseHistory.MaxBodyCharacters, cut.Body.Length);
        Assert.NotNull(cut.BodyNote);

        var picture = new ApiResponse { StatusCode = 200, Body = [0x89, 0x50, 0x4E, 0x47, 0, 1, 2], Text = "\u0089PNG", MediaType = "image/png" };
        var binary = ResponseHistory.Record(picture, new ApiRequest { Url = "https://example.com" }, null, null);
        Assert.Equal("", binary.Body);
        Assert.Contains("binary", binary.BodyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(7, binary.SizeBytes);
    }

    [Fact]
    public void ResponsesThatDifferOnlyInDateAreTheSame()
    {
        var before = ResponseHistory.Record(Response("""{"b":1,"a":[1,2]}""", headers: [new KeyValue("Date", "Mon"), new KeyValue("Content-Type", "application/json")]), new ApiRequest { Url = "https://e.com" }, null, null);
        var after = ResponseHistory.Record(Response("""{ "b": 1, "a": [1, 2] }""", headers: [new KeyValue("Content-Type", "application/json"), new KeyValue("Date", "Tue"), new KeyValue("X-Request-Id", "9")]), new ApiRequest { Url = "https://e.com" }, null, null);

        var same = ResponseComparison.Compare(before, after);
        Assert.True(same.Same);
        Assert.Empty(same.Differences);
        Assert.Equal(same.Before, same.After);
        // Bodies are indented before they are compared, so a diff shows lines, not one long line.
        Assert.Contains("\n  \"b\": 1,\n", same.After, StringComparison.Ordinal);
    }

    [Fact]
    public void ADifferentBodyStatusOrHeaderIsNamed()
    {
        var before = ResponseHistory.Record(Response("""{"n":1}""", headers: [new KeyValue("Cache-Control", "no-cache")]), new ApiRequest { Url = "https://e.com" }, null, null);
        var after = ResponseHistory.Record(Response("""{"n":2}""", status: 500, headers: [new KeyValue("Cache-Control", "max-age=60")]), new ApiRequest { Url = "https://e.com" }, null, null);

        var diff = ResponseComparison.Compare(before, after);
        Assert.False(diff.Same);
        Assert.Equal(["Status 200 → 500", "Body", "Headers"], diff.Differences);
        Assert.Contains("\"n\": 1", diff.Before, StringComparison.Ordinal);
        Assert.Contains("\"n\": 2", diff.After, StringComparison.Ordinal);
        Assert.Contains("Cache-Control: max-age=60", diff.After, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHistoryRoundTripsAndKeepsFieldsItDoesNotKnow()
    {
        var store = new ResponseHistoryStore(_directory, "/work/Shop/Shop.sln");
        var file = new ResponseHistoryFile { RequestId = "abc" };
        ResponseHistory.Add(file, Entry("""{"ok":true}"""));
        ResponseHistory.Pin(file, file.Entries[0].Id);
        await store.SaveAsync(file);

        // A newer build adds a field; this one keeps it through a load and a save.
        var path = Path.Combine(store.Directory, "abc.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["entries"]![0]!["comment"] = "from a newer build";
        await File.WriteAllTextAsync(path, json.ToJsonString());

        var loaded = await store.LoadAsync("abc");
        Assert.True(Assert.Single(loaded.Entries).IsExample);
        Assert.Equal("""{"ok":true}""", loaded.Entries[0].Body);
        await store.SaveAsync(loaded);
        Assert.Contains("from a newer build", await File.ReadAllTextAsync(path), StringComparison.Ordinal);

        loaded.Entries.Clear();
        await store.SaveAsync(loaded);
        Assert.False(File.Exists(path));
        Assert.Empty((await store.LoadAsync("missing")).Entries);
    }

    [Fact]
    public async Task EachSolutionHasItsOwnHistoriesAndAnUnreadableOneIsSetAside()
    {
        Assert.NotEqual(ResponseHistoryStore.ScopeOf("/work/A/App.sln"), ResponseHistoryStore.ScopeOf("/work/B/App.sln"));
        Assert.Equal(ResponseHistoryStore.ScopeOf("/work/A/App.sln"), ResponseHistoryStore.ScopeOf("/work/A/App.sln"));
        Assert.StartsWith("App-", ResponseHistoryStore.ScopeOf("/work/A/App.sln"), StringComparison.Ordinal);
        Assert.Equal("no-solution", ResponseHistoryStore.ScopeOf(null));

        var first = new ResponseHistoryStore(_directory, "/work/A/App.sln");
        var second = new ResponseHistoryStore(_directory, "/work/B/App.sln");
        var file = new ResponseHistoryFile { RequestId = "same" };
        ResponseHistory.Add(file, Entry());
        await first.SaveAsync(file);
        Assert.Single((await first.LoadAsync("same")).Entries);
        Assert.Empty((await second.LoadAsync("same")).Entries);

        await File.WriteAllTextAsync(Path.Combine(first.Directory, "broken.json"), "{ not json");
        Assert.Empty((await first.LoadAsync("broken")).Entries);
        Assert.Single(Directory.GetFiles(first.Directory, "broken.json.unreadable-*"));
        await Assert.ThrowsAsync<ArgumentException>(() => first.LoadAsync("../.."));
    }

    [Fact]
    public async Task TheFolderKeepsOnlyTheNewestHistories()
    {
        var store = new ResponseHistoryStore(_directory, null);
        Directory.CreateDirectory(store.Directory);
        for (var i = 0; i < ResponseHistoryStore.MaxFiles + 5; i++)
        {
            var path = Path.Combine(store.Directory, $"old{i}.json");
            await File.WriteAllTextAsync(path, "{}");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1).AddSeconds(i));
        }
        var file = new ResponseHistoryFile { RequestId = "fresh" };
        ResponseHistory.Add(file, Entry());
        await store.SaveAsync(file);

        var left = Directory.GetFiles(store.Directory, "*.json").Select(Path.GetFileName).ToList();
        Assert.Equal(ResponseHistoryStore.MaxFiles, left.Count);
        Assert.Contains("fresh.json", left);
        Assert.DoesNotContain("old0.json", left);
    }

    [Fact]
    public async Task AStoreFromBeforeTheseFieldsLoadsAndOneWrittenNowKeepsThem()
    {
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);
        Directory.CreateDirectory(Path.Combine(_directory, "collections"));
        // Written by the previous build: no saved messages, no code link.
        await File.WriteAllTextAsync(Path.Combine(_directory, "collections", "c1.json"), """{"name":"Old","requests":[{"id":"r1","name":"List","method":"GET","url":"https://e.com/items"}]}""");
        var collection = Assert.Single(await store.LoadCollectionsAsync());
        var request = Assert.Single(collection.Requests);
        Assert.Null(request.Messages);
        Assert.Null(request.Code);

        request.Messages = [new SavedMessage { Name = "Ping", Text = """{"type":"ping"}""", IsJson = true }];
        request.Code = new CodeLink { FilePath = "/src/Api.cs", Line = 12, Column = 5, Kind = "HttpClient call" };
        await store.SaveCollectionAsync(collection);
        var text = await File.ReadAllTextAsync(Path.Combine(_directory, "collections", "c1.json"));
        // The previous build reads the file with the same options and keeps unknown fields in Extra; they must be plain JSON.
        var reloaded = JsonSerializer.Deserialize<ApiCollection>(text, ApiJson.Options)!;
        Assert.Equal("Ping", reloaded.Requests[0].Messages![0].Name);
        Assert.Equal(12, reloaded.Requests[0].Code!.Line);
        Assert.DoesNotContain("\"messages\"", JsonSerializer.Serialize(new ApiRequest(), ApiJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void RequestsFromCodeAreAddedOnceByMethodAndAddress()
    {
        var collection = new ApiCollection { Name = "Shop.Api" };
        collection.Requests.Add(new ApiRequest { Method = "GET", Url = "{{baseUrl}}/api/orders/{orderId}" });
        var found = new[]
        {
            CodeRequests.Create("get", "{{baseUrl}}/api/orders/{id}", "", new CodeLink { FilePath = "/src/OrdersController.cs", Line = 20 }),
            CodeRequests.Create("POST", "{{baseUrl}}/api/orders", "Create order", null),
            CodeRequests.Create("POST", "{{baseUrl}}/API/orders/", "Again", null),
            CodeRequests.Create("GET", "{{baseUrl}}/api/search?q={{term}}", "Search", null),
        };

        Assert.Equal(2, CodeRequests.AddMissing(collection, found));
        Assert.Equal(["GET", "POST", "GET"], collection.Requests.Select(request => request.Method));
        Assert.Equal("{{baseUrl}}/api/search", collection.Requests[2].Url);
        Assert.Equal("q", Assert.Single(collection.Requests[2].Query).Key);
        Assert.Contains(collection.Variables, variable => variable.Key == "baseUrl");
        Assert.Equal("id", Assert.Single(found[0].PathParameters).Key);
        Assert.Equal(0, CodeRequests.AddMissing(collection, found));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
