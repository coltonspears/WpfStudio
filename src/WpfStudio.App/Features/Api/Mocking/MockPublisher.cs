using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Brings the edited routes and settings to the running server and to their file. What is added or switched gets there at
/// once. What is typed waits for a pause, so that a keystroke never copies every route.
/// </summary>
internal sealed class MockPublisher :
    ObservableRecipient,
    IRecipient<MockEditedMessage>,
    IRecipient<MockRoutesChangedMessage>,
    IRecipient<KeyValueTableEditedMessage>
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);

    private readonly IMockServerHost _host;
    private readonly MockServer _server;
    private readonly MockDefinitionFile _file;
    private readonly MockSettingsViewModel _settings;
    private readonly MockRoutesViewModel _routes;
    private Task? _loading;

    /// <summary>
    /// Starts listening on the <paramref name="messenger"/> of the mock server's panel. Nothing is read yet.
    /// </summary>
    public MockPublisher(
        IMessenger messenger,
        IMockServerHost host,
        MockServer server,
        MockDefinitionFile file,
        MockSettingsViewModel settings,
        MockRoutesViewModel routes)
        : base(messenger)
    {
        _host = host;
        _server = server;
        _file = file;
        _settings = settings;
        _routes = routes;
        IsActive = true;
    }

    private bool IsLoaded => _loading is { IsCompleted: true };

    /// <summary>
    /// Shows the saved routes and settings. Only the first call reads them; later ones wait for that.
    /// </summary>
    public Task LoadAsync() => _loading ??= ReadAsync();

    /// <summary>
    /// Has the server answer with the routes and settings as they are now, from the next request on.
    /// </summary>
    public void Publish() => _server.Configure(ToDefinition(), _settings.Environment?.Variables);

    /// <summary>
    /// Saves without waiting for a pause, and publishes to a running server.
    /// </summary>
    public async Task SaveNowAsync()
    {
        if (IsLoaded)
        {
            await _file.SaveNowAsync(PublishIfRunning);
        }
    }

    /// <summary>
    /// Something was typed.
    /// </summary>
    public void Receive(MockEditedMessage message) => PublishAfter(TypingPause);

    /// <summary>
    /// A condition or a header was typed.
    /// </summary>
    public void Receive(KeyValueTableEditedMessage message) => PublishAfter(TypingPause);

    /// <summary>
    /// Something was added, removed or switched.
    /// </summary>
    public void Receive(MockRoutesChangedMessage message) => PublishAfter(TimeSpan.Zero);

    private async Task ReadAsync()
    {
        var definition = await _file.ReadAsync();
        _settings.Load(definition, _host.ActiveEnvironment);
        _routes.Load(definition.Routes);
    }

    private void PublishAfter(TimeSpan delay)
    {
        // Showing what was read changes the same properties, which is no edit.
        if (IsLoaded)
        {
            _file.SaveLater(delay, PublishIfRunning);
        }
    }

    private MockDefinition PublishIfRunning()
    {
        var definition = ToDefinition();
        if (_server.IsRunning)
        {
            _server.Configure(definition, _settings.Environment?.Variables);
        }

        return definition;
    }

    private MockDefinition ToDefinition()
    {
        var definition = _file.CopySaved();
        _settings.WriteTo(definition);
        definition.Routes = _routes.ToModels();

        return definition;
    }
}
