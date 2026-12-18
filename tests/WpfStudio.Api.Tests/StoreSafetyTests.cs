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
        var request = """{"name":"Unsaved edits","url":"https://example.com","bodyMode":"Carrier"}""";
        var text = name switch
        {
            "session.json" => "{\"tabs\":[{\"request\":" + request + ",\"isDirty\":true}]}",
            "history.json" => "[{\"request\":" + request + "}]",
            _ => "{\"environments\":[{\"name\":\"Staging\",\"variables\":[{\"key\":\"k\",\"value\":\"v\",\"kind\":\"Carrier\"}]}],\"activeEnvironmentId\":{\"bad\":1}}",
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

    [Fact]
    public async Task ASendOrRunWritesOnlyItsValueIntoTheCollectionAsItIsOnDiskNow()
    {
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);
        var collection = new ApiCollection
        {
            Name = "Shop",
            Variables = [new KeyValue("orderId", "1")],
            Auth = new ApiAuth { OAuth = new OAuthSettings { Token = new OAuthToken { AccessToken = "old" } } },
            Requests = [new ApiRequest { Name = "List", Auth = new ApiAuth { OAuth = new OAuthSettings() } }],
        };
        await store.SaveCollectionAsync(collection);
        var requestId = collection.Requests[0].Id;
        // Another WpfStudio window adds a request and a variable after this one loaded the collection.
        var other = Assert.Single(await new ApiStore(_directory, PlainSecretProtector.Instance).LoadCollectionsAsync());
        other.Requests.Add(new ApiRequest { Name = "Added elsewhere" });
        other.Variables.Add(new KeyValue("region", "eu"));
        await store.SaveCollectionAsync(other);

        var token = new OAuthToken { AccessToken = "new" };
        Assert.True(await store.UpdateCollectionAsync(collection.Id, saved =>
            StoreMerge.SetVariables(saved.Variables, [new KeyValue("orderId", "42")]) | StoreMerge.SetCollectionToken(saved, token) | StoreMerge.SetRequestToken(saved, requestId, token)));

        var result = Assert.Single(await store.LoadCollectionsAsync());
        Assert.Equal(["List", "Added elsewhere"], result.Requests.Select(request => request.Name));
        Assert.Equal("42", result.Variables.Single(variable => variable.Key == "orderId").Value);
        Assert.Equal("eu", result.Variables.Single(variable => variable.Key == "region").Value);
        Assert.Equal("new", result.Auth.OAuth!.Token!.AccessToken);
        Assert.Equal("new", result.Requests[0].Auth.OAuth!.Token!.AccessToken);
    }

    [Fact]
    public async Task ASendWritesOnlyItsValueIntoTheEnvironmentsAsTheyAreOnDiskNow()
    {
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);
        var dev = new ApiEnvironment { Name = "Dev", Variables = [new KeyValue("token", "a")] };
        await store.SaveEnvironmentsAsync(new EnvironmentFile { Environments = [dev], ActiveEnvironmentId = dev.Id });
        var other = await new ApiStore(_directory, PlainSecretProtector.Instance).LoadEnvironmentsAsync();
        other.Environments.Add(new ApiEnvironment { Name = "Staging" });
        other.Environments[0].Variables.Add(new KeyValue("host", "dev.example.com"));
        await store.SaveEnvironmentsAsync(other);

        Assert.True(await store.UpdateEnvironmentsAsync(file => StoreMerge.SetVariables(file.Environments.Single(environment => environment.Id == dev.Id).Variables, [new KeyValue("token", "b")])));

        var result = await store.LoadEnvironmentsAsync();
        Assert.Equal(["Dev", "Staging"], result.Environments.Select(environment => environment.Name));
        Assert.Equal("b", result.Environments[0].Variables.Single(variable => variable.Key == "token").Value);
        Assert.Equal("dev.example.com", result.Environments[0].Variables.Single(variable => variable.Key == "host").Value);
        Assert.Equal(dev.Id, result.ActiveEnvironmentId);
    }

    [Fact]
    public async Task ADeletedOrUnreadableCollectionIsNeverWrittenBack()
    {
        var store = new ApiStore(_directory, PlainSecretProtector.Instance);
        var deleted = new ApiCollection { Name = "Deleted" };
        var broken = new ApiCollection { Name = "Broken" };
        await store.SaveCollectionAsync(deleted);
        await store.SaveCollectionAsync(broken);
        await store.DeleteCollectionAsync(deleted.Id);
        var brokenPath = Assert.Single(Directory.GetFiles(Path.Combine(_directory, "collections"), "*.json"));
        await File.WriteAllTextAsync(brokenPath, "{ not json");

        Assert.False(await store.UpdateCollectionAsync(deleted.Id, saved => StoreMerge.SetVariables(saved.Variables, [new KeyValue("a", "1")])));
        Assert.False(await store.UpdateCollectionAsync(broken.Id, saved => StoreMerge.SetVariables(saved.Variables, [new KeyValue("a", "1")])));

        Assert.Equal([brokenPath], Directory.GetFiles(Path.Combine(_directory, "collections"), "*.json"));
        Assert.Equal("{ not json", await File.ReadAllTextAsync(brokenPath));
    }

    [Fact]
    public void AnEditorOpenDuringASendKeepsTheValueAndTokenTheSendStored()
    {
        List<KeyValue> opened = [new("orderId", "1"), new("host", "a")];
        // While the editor was open a send captured orderId and a new variable, and renewed the token.
        List<KeyValue> current = [new("orderId", "42"), new("host", "a"), new("cursor", "c9")];
        // The user changed host in the editor and left orderId alone.
        List<KeyValue> edited = [new("orderId", "1"), new("host", "b")];

        var saved = StoreMerge.KeepNewerValues(opened, current, edited);

        Assert.Equal(["orderId=42", "host=b", "cursor=c9"], saved.Select(variable => variable.Key + "=" + variable.Value));
        var before = new OAuthToken { AccessToken = "old" };
        var renewed = new OAuthToken { AccessToken = "renewed" };
        Assert.Same(renewed, StoreMerge.KeepNewerToken(before, renewed, ApiJson.Clone(before)));
        var signedInInEditor = new OAuthToken { AccessToken = "mine" };
        Assert.Same(signedInInEditor, StoreMerge.KeepNewerToken(before, renewed, signedInInEditor));
        Assert.Null(StoreMerge.KeepNewerToken(before, before, null));
        // A renewal can return the access token it already had: its new refresh token and expiry are still the ones to keep.
        var sameAccess = new OAuthToken { AccessToken = "old", RefreshToken = "rotated", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        Assert.Same(sameAccess, StoreMerge.KeepNewerToken(before, sameAccess, ApiJson.Clone(before)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
