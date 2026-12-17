using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>A request's kept responses, its live stream and the requests found in code, as the API client shows them.</summary>
public sealed class ApiClientStreamsTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiClientStreamsTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private ApiClientViewModel? _client;

    private async Task<ApiClientViewModel> ClientAsync()
    {
        _client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        await _client.InitializeAsync();
        return _client;
    }

    [Fact]
    public async Task AWebSocketAddressConnectsInsteadOfSending()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;

        tab.UrlText = "https://api.example.com/items";
        Assert.Equal(("Send", false), (tab.SendLabel, tab.IsWebSocket));
        tab.UrlText = "wss://api.example.com/live";
        Assert.Equal(("Connect", true), (tab.SendLabel, tab.IsWebSocket));
        Assert.False(tab.Stream.CanSend);
    }

    [Fact]
    public async Task EarlierResponsesShowWithoutASendAndADraftSaysWhereTheyAreKept()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        Assert.False(tab.ShowResponsePanel);

        tab.ShowHistoryCommand.Execute(null);

        Assert.Equal(ApiRequestTabViewModel.HistorySection, tab.ResponseSection);
        Assert.True(tab.ShowResponsePanel);
        Assert.True(tab.History.IsDraft);
        Assert.False(tab.History.HasEntries);
        Assert.Contains("Save it to a collection", tab.History.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindingRequestsInCodeNeedsASolution()
    {
        var client = await ClientAsync();
        Assert.False(client.CodeSearch.CanSearch);

        await client.CodeSearch.FindCommand.ExecuteAsync(null);

        Assert.False(client.CodeSearch.HasResults);
        Assert.StartsWith("Open a solution", client.CodeSearch.Summary, StringComparison.Ordinal);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }
}
