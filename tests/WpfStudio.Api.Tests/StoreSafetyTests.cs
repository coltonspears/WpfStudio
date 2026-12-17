using System.Text.Json.Nodes;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;

namespace WpfStudio.Api.Tests;

/// <summary>What the store does with files it cannot read, and with fields it does not know.</summary>
public sealed class StoreSafetyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-api-safety-" + Guid.NewGuid().ToString("N"));

    private string PathOf(string name) => Path.Combine(_directory, name);

    [Theory]
    [InlineData("session.json")]
    [InlineData("history.json")]
    [InlineData("environments.json")]
    public async Task AFileThisBuildCannotReadIsSetAsideAndNamedNotReplaced(string name)
    {
        Directory.CreateDirectory(_directory);
        // Written by a newer build: a body kind this build does not know.
        var request = """{"name":"Unsaved edits","url":"https://example.com","bodyMode":"Grpc"}""";
        var text = name switch
        {
            "session.json" => "{\"tabs\":[{\"request\":" + request + ",\"isDirty\":true}]}",
            "history.json" => "[{\"request\":" + request + "}]",
            _ => "{\"environments\":[{\"name\":\"Staging\",\"variables\":[{\"key\":\"k\",\"value\":\"v\",\"kind\":\"Grpc\"}]}],\"activeEnvironmentId\":{\"bad\":1}}",
        };
        await File.WriteAllTextAsync(PathOf(name), text);
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);

        _ = name switch
        {
            "session.json" => (object)await store.LoadSessionAsync(),
            "history.json" => await store.LoadHistoryAsync(),
            _ => await store.LoadEnvironmentsAsync(),
        };
        await store.SaveSessionAsync(new SessionFile());
        await store.SaveHistoryAsync([]);
        await store.SaveEnvironmentsAsync(new EnvironmentFile());

        var aside = Assert.Single(Directory.GetFiles(_directory, name + ".unreadable-*"));
        Assert.Equal(text, await File.ReadAllTextAsync(aside));
        Assert.Contains(store.Problems, problem => problem.Contains(Path.GetFileName(aside), StringComparison.Ordinal));
    }

    [Fact]
    public async Task FieldsThisBuildDoesNotKnowSurviveALoadAndASave()
    {
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);
        var collection = new ApiCollection { Name = "Shop", Variables = [new KeyValue("a", "1")], Requests = [new ApiRequest { Name = "List" }] };
        await store.SaveCollectionAsync(collection);
        var path = Assert.Single(Directory.GetFiles(Path.Combine(_directory, "collections"), "*.json"));
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["colour"] = "teal";
        json["requests"]![0]!["preRequestSteps"] = new JsonArray("wait 1s");
        json["variables"]![0]!["scope"] = "team";
        await File.WriteAllTextAsync(path, json.ToJsonString());
        await store.SaveSessionAsync(new SessionFile { Tabs = [new SessionTab { Request = new ApiRequest { Name = "Draft" } }] });
        var session = JsonNode.Parse(await File.ReadAllTextAsync(PathOf("session.json")))!;
        session["layout"] = "split";
        session["tabs"]![0]!["pinned"] = true;
        await File.WriteAllTextAsync(PathOf("session.json"), session.ToJsonString());

        var loaded = Assert.Single(await store.LoadCollectionsAsync());
        loaded.Name = "Renamed";
        await store.SaveCollectionAsync(loaded);
        await store.SaveSessionAsync(await store.LoadSessionAsync());

        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Equal("Renamed", (string?)saved["name"]);
        Assert.Equal("teal", (string?)saved["colour"]);
        Assert.Equal("wait 1s", (string?)saved["requests"]![0]!["preRequestSteps"]![0]);
        Assert.Equal("team", (string?)saved["variables"]![0]!["scope"]);
        var savedSession = JsonNode.Parse(await File.ReadAllTextAsync(PathOf("session.json")))!;
        Assert.Equal("split", (string?)savedSession["layout"]);
        Assert.True((bool?)savedSession["tabs"]![0]!["pinned"]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
