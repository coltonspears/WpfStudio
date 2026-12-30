using System.Globalization;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The API client's mock server: routes made from a collection, from its OpenAPI description or by hand, served on
/// 127.0.0.1 so the application being written can run against them, with a log of what it received. The server stops
/// when the solution closes or the IDE exits. Nothing here runs at start: the routes are read when the mock server is
/// first opened.
/// </summary>
public sealed partial class MockServerViewModel : ObservableObject, IMockServerHost
{
    private readonly ApiClientViewModel _owner;
    private readonly MockServer _server;
    private readonly MockPublisher _publisher;
    private string? _workspace;
    private string? _startedIn;

    /// <summary>
    /// Makes the panel. The <paramref name="messenger"/> is its own, on which its parts say what is edited.
    /// </summary>
    internal MockServerViewModel(
        IMessenger messenger,
        ApiClientViewModel owner,
        ApiStore store,
        CancellationToken lifetime,
        MockServerOptions? options = null)
    {
        _owner = owner;
        _workspace = owner.WorkspaceDirectory;
        Settings = new MockSettingsViewModel(messenger, owner.Environments);
        Routes = new MockRoutesViewModel(messenger, this);
        Import = new MockRouteImportViewModel(this, Routes, store, lifetime);
        _server = new MockServer(options);
        _server.RequestHandled += Log.Add;
        var file = new MockDefinitionFile(store, this, lifetime);
        _publisher = new MockPublisher(messenger, this, _server, file, Settings, Routes);

        // The IDE closing ends the server with it; the port is released at once.
        lifetime.Register(() => _server.StopAsync().Forget());
    }

    /// <summary>
    /// The port, CORS and the environment.
    /// </summary>
    public MockSettingsViewModel Settings { get; }

    /// <summary>
    /// The routes and the editor of the selected one.
    /// </summary>
    public MockRoutesViewModel Routes { get; }

    /// <summary>
    /// Makes routes from a collection.
    /// </summary>
    public MockRouteImportViewModel Import { get; }

    /// <summary>
    /// The requests received.
    /// </summary>
    public MockLogViewModel Log { get; } = new();

    /// <summary>
    /// The panel is shown. The server runs on while it is closed.
    /// </summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>
    /// The server is listening.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseAddress))]
    [NotifyPropertyChangedFor(nameof(ButtonLabel))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    [NotifyCanExecuteChangedFor(nameof(CopyAddressCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseInEnvironmentCommand))]
    public partial bool IsRunning { get; set; }

    /// <summary>
    /// What the server or the last action said.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>
    /// The address requests go to while running, such as http://127.0.0.1:5050.
    /// </summary>
    public string BaseAddress => _server.BaseAddress ?? "";

    /// <summary>
    /// The API client's toolbar button: says when the server is running, and where.
    /// </summary>
    public string ButtonLabel => IsRunning
        ? "Mock :" + _server.Port.ToString(CultureInfo.InvariantCulture)
        : "Mock server";

    /// <summary>
    /// Reads before the address: whether the server runs.
    /// </summary>
    public string StateText => IsRunning ? "Running at" : "Stopped";

    /// <inheritdoc/>
    public ApiEnvironment ActiveEnvironment => _owner.ActiveEnvironment;

    /// <summary>
    /// Opens the mock server over the API client, reading its routes the first time.
    /// </summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        IsOpen = true;
        Import.Offer(_owner.Collections.ToList(), _owner.SelectedNode?.Collection);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        IsOpen = false;
        await _publisher.SaveNowAsync();
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        await LoadAsync();
        if (IsRunning)
        {
            return;
        }

        var port = Settings.ShouldUseFreePort ? 0 : Settings.Port;
        if (port is < 0 or > 65535)
        {
            Report("Choose a port from 1 to 65535, or turn on Free port.");
            return;
        }

        try
        {
            Log.ChangeOnThisThread();
            _publisher.Publish();
            _server.Start(port);
            _startedIn = _workspace;
            IsRunning = true;

            var routes = Routes.Items.Count(route => route.IsEnabled);
            Report($"Mock server running at {BaseAddress} with {(routes == 1 ? "1 route" : routes + " routes")}. Only this computer can reach it.");
        }
        catch (SocketException error) when (IsPortTaken(error))
        {
            Report($"Port {port} is in use or reserved. Choose another port, or turn on Free port.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Report($"The mock server could not start on port {port}: {error.Message}");
        }
    }

    [RelayCommand]
    private Task StopAsync() => StopServerAsync("Mock server stopped.");

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void CopyAddress() => _owner.CopyText(BaseAddress, "Copied " + BaseAddress);

    /// <summary>
    /// Points a variable of the chosen environment, baseUrl by default, at the running mock.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private async Task UseInEnvironmentAsync()
    {
        if (Settings.Environment is not { Id.Length: > 0 } environment)
        {
            Report("Choose an environment first. Its variable is set to the mock's address.");
            return;
        }

        var name = Settings.VariableName.Trim();
        if (name.Length == 0 || name.Contains("{{", StringComparison.Ordinal) || name.Contains("}}", StringComparison.Ordinal))
        {
            Report("Type the name of the variable to set, such as baseUrl.");
            return;
        }

        var address = BaseAddress;
        KeyValue[] values = [new KeyValue(name, address)];
        StoreMerge.SetVariables(environment.Variables, values);
        foreach (var tab in _owner.Tabs)
        {
            tab.PreviewVariables();
        }

        _publisher.Publish();
        if (await _owner.UpdateEnvironmentAsync(environment, variables => StoreMerge.SetVariables(variables, values)))
        {
            Report($"{environment.Name} now sends {{{{{name}}}}} to {address}. Choose {environment.Name} as the API client's environment to use it.");
        }
    }

    /// <inheritdoc/>
    public Task LoadAsync() => _publisher.LoadAsync();

    /// <inheritdoc/>
    public Task<bool> ConfirmAsync(string title, string message) => _owner.ConfirmAsync(title, message);

    /// <inheritdoc/>
    public MockResponse? LastResponseTo(ApiCollection collection, ApiRequest request)
    {
        var tab = _owner.Tabs.FirstOrDefault(tab =>
            tab.SavedRequestId == request.Id && tab.CollectionId == collection.Id);

        return tab?.Response?.Response?.ToMock();
    }

    /// <inheritdoc/>
    public void Report(string status)
    {
        Status = status;
        _owner.Report(status);
    }

    /// <summary>
    /// The open solution's folder changed: a server started while the solution that closed was open is stopped.
    /// </summary>
    internal void WorkspaceChanged(string? directory)
    {
        _workspace = directory;
        var isStillOpen = string.Equals(_startedIn, directory, StringComparison.OrdinalIgnoreCase);
        if (!IsRunning || _startedIn is null || isStillOpen)
        {
            return;
        }

        StopServerAsync("Mock server stopped because the solution it was started with closed.")
            .Forget(fault => Report("The mock server could not be stopped: " + fault.Message));
    }

    private async Task StopServerAsync(string done)
    {
        var wasRunning = IsRunning;
        IsRunning = false;

        // Said before waiting for the connections to end: the port is free once the stop begins, and a start that
        // follows at once must not have its own message replaced by this one when the wait is over.
        if (wasRunning)
        {
            Report(done);
        }

        await _server.StopAsync();
    }

    private static bool IsPortTaken(SocketException error) =>
        error.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied;
}
