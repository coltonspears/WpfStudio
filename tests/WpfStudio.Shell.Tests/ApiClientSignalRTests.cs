using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Streams;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>A request as a SignalR hub, as the API client's stream view shows it: its kind, Invoke row and log filter.</summary>
public sealed class ApiClientSignalRTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiClientSignalRTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private ApiClientViewModel? _client;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException) { }
        catch (IOException) { }
    }

    private async Task<ApiClientViewModel> ClientAsync()
    {
        _client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        await _client.InitializeAsync();
        return _client;
    }

    private async Task<ApiRequestTabViewModel> NewTabAsync()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        return client.SelectedTab!;
    }

    [Fact]
    public async Task TheHubKindIsSavedAndRestoredWithItsMethods()
    {
        var client = await ClientAsync();
        var hub = new SignalRRequestSettings
        {
            IsHub = true, SkipNegotiation = true,
            Methods = [new() { Name = "Send", Arguments = "[\"hi\", 3]" }, new() { Name = "Join", Arguments = "[\"lobby\"]" }],
        };
        client.OpenFromCode(new ApiRequest { Url = "https://localhost:5001/chat", Messages = [new SavedMessage { Name = "Ping", Text = "{}" }, hub.ToSavedMessage()] });
        var tab = client.SelectedTab!;

        Assert.True(tab.Stream.IsHub);
        Assert.True(tab.Stream.SkipNegotiation);
        Assert.True(tab.Stream.IsActive);
        Assert.Equal(("Connect", true), (tab.SendLabel, tab.IsWebSocket));
        Assert.Equal(["Send", "Join"], tab.Stream.HubMethods);
        Assert.Equal(("Send", "[\"hi\", 3]"), (tab.Stream.HubMethod, tab.Stream.HubArguments));
        Assert.Equal("Ping", Assert.Single(tab.Stream.SavedMessages).Name);

        tab.Stream.HubMethod = "Join";
        Assert.Equal("[\"lobby\"]", tab.Stream.HubArguments);

        var (messages, saved) = SignalRRequestSettings.Split(tab.ToModel().Messages);
        Assert.Equal("Ping", Assert.Single(messages).Name);
        Assert.NotNull(saved);
        Assert.True(saved.IsHub);
        Assert.True(saved.SkipNegotiation);
        Assert.Equal(["Send", "Join"], saved.Methods.Select(method => method.Name));

        tab.Stream.IsHub = false;
        Assert.True(tab.IsDirty);
        Assert.Equal(("Send", false), (tab.SendLabel, tab.IsWebSocket));
    }

    [Fact]
    public async Task APlainRequestKeepsNoHubSettings()
    {
        var tab = await NewTabAsync();
        tab.UrlText = "https://api.example.com/items";
        Assert.Null(tab.ToModel().Messages);
        Assert.False(tab.Stream.IsActive);
    }

    [Fact]
    public async Task InvalidArgumentsDisableInvokeAndSayWhy()
    {
        var tab = await NewTabAsync();
        tab.Stream.IsHub = true;
        tab.Stream.HubMethod = "Send";

        tab.Stream.HubArguments = "{\"text\": \"hi\"}";
        Assert.True(tab.Stream.HasArgumentsError);
        Assert.StartsWith("Arguments are a JSON array", tab.Stream.ArgumentsError, StringComparison.Ordinal);
        Assert.False(tab.Stream.CanInvoke);

        tab.Stream.HubArguments = "[\"hi\", ";
        Assert.StartsWith("Not valid JSON", tab.Stream.ArgumentsError, StringComparison.Ordinal);

        tab.Stream.HubArguments = "[\"hi\", 3]";
        Assert.False(tab.Stream.HasArgumentsError);
        // Still not connected.
        Assert.False(tab.Stream.CanInvoke);
    }

    [Fact]
    public async Task TheFilterListsTheTargetsSeenAndKeepsOnlyTheChosenOnes()
    {
        var tab = await NewTabAsync();
        tab.Stream.IsHub = true;
        var at = DateTimeOffset.Now;
        tab.Stream.ShowHubEvents(
        [
            new(SignalREventKind.Status, "Handshake accepted. Listening to the hub.", at),
            new(SignalREventKind.Invocation, "[\"hi\"]", at, null, "ReceiveMessage"),
            new(SignalREventKind.Sent, "{\"type\":1}", at, "1", "Send"),
            new(SignalREventKind.Result, "\"ok\"", at, "1", "Send"),
            new(SignalREventKind.Ping, "", at),
            new(SignalREventKind.Invocation, "[\"bye\"]", at, null, "ReceiveMessage"),
        ]);

        Assert.Equal([ApiStreamViewModel.AllTargets, "ReceiveMessage", "Send"], tab.Stream.HubTargets);
        // Pings are hidden until Show pings.
        Assert.Equal(5, tab.Stream.Entries.Count);
        Assert.Equal("#1", "#" + tab.Stream.Entries.Single(entry => entry.Kind.StartsWith('✓')).Id);

        tab.Stream.TargetFilter = "ReceiveMessage";
        Assert.Equal(["[\"hi\"]", "[\"bye\"]"], tab.Stream.Entries.Select(entry => entry.Data));

        tab.Stream.TargetFilter = ApiStreamViewModel.AllTargets;
        tab.Stream.ShowPings = true;
        Assert.Equal(6, tab.Stream.Entries.Count);

        tab.Stream.CopyEntryCommand.Execute(tab.Stream.Entries[1]);
        Assert.Equal("[\n  \"hi\"\n]", _desktop.Copied[^1].ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task AnAnswerLikeAHubsOffersToConnectAsOne()
    {
        var tab = await NewTabAsync();
        tab.UrlText = "https://localhost:5001/chat";

        tab.Response = ApiResponseViewModel.From(new ApiResponse { StatusCode = 400, ReasonPhrase = "Bad Request", Text = "Connection ID required" });

        Assert.True(tab.Stream.ShowHubOffer);
        Assert.True(tab.Stream.IsActive);
        Assert.Equal(ApiRequestTabViewModel.StreamSection, tab.ResponseSection);
        Assert.False(tab.Stream.IsHub);
    }
}
