namespace WpfStudio.App.Features.Api;

/// <summary>The mock server, made when first asked for so that it costs nothing until it is used.</summary>
public sealed partial class ApiClientViewModel
{
    private MockServerViewModel? _mockServer;

    /// <summary>Canned responses on 127.0.0.1 for the application being written. It stops when this client is disposed, as the IDE exits.</summary>
    public MockServerViewModel MockServer => _mockServer ??= new MockServerViewModel(this, _store, _lifetime.Token);
}
