using System.Collections.ObjectModel;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Import;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The API client's mock server: routes made from a collection, from its OpenAPI description or by hand, served on
/// 127.0.0.1 so the application being written can run against them, with a log of what it received. The routes are
/// saved in a file of their own beside the collections. The server stops when the solution closes or the IDE exits.
/// Nothing here runs at start: the routes are read when the mock server is first opened.
/// </summary>
public sealed partial class MockServerViewModel : ObservableObject, IRecipient<MockRouteChangedMessage>, IDisposable
{
    /// <summary>The most requests the log keeps; older ones are dropped.</summary>
    public const int LogLimit = 500;
    private readonly ApiClientViewModel _owner;
    private readonly ApiStore _store;
    private readonly IMessenger _messenger;
    private readonly CancellationToken _lifetime;
    private readonly MockServer _server;
    private MockDefinition _definition = new();
    private Task? _loading;
    private bool _applying;
    private CancellationTokenSource? _pendingSave;
    private SynchronizationContext? _ui;
    private string? _workspace;
    private string? _startedIn;

    internal MockServerViewModel(ApiClientViewModel owner, ApiStore store, CancellationToken lifetime, MockServerOptions? options = null)
    {
        _owner = owner;
        _store = store;
        _messenger = owner.Messenger;
        _lifetime = lifetime;
        _server = new MockServer(options);
        _server.RequestHandled += Received;
        _workspace = owner.WorkspaceDirectory;
        _messenger.RegisterAll(this);
        // The IDE closing ends the server with it; the port is released at once.
        lifetime.Register(() => _server.StopAsync().Forget());
    }

    public void Receive(MockRouteChangedMessage message)
    {
        if (Routes.Contains(message.Source))
        {
            RoutesChanged(immediately: message.Immediate);
        }
    }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        _server.RequestHandled -= Received;
        foreach (var route in Routes)
        {
            route.Dispose();
        }
        _pendingSave?.Cancel();
        _pendingSave?.Dispose();
        _pendingSave = null;
    }

    public static IReadOnlyList<Choice<int>> CommonStatuses { get; } = MockStatusCodes.Common.Select(entry => new Choice<int>(entry.Code, MockStatusCodes.Label(entry.Code))).ToList();
    public IReadOnlyList<string> Methods { get; } = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", MockRouter.AnyMethod];
    public IReadOnlyList<string> ContentTypes { get; } = ["application/json", "application/problem+json", "text/plain", "text/html", "application/xml", "text/xml", "text/csv", "application/octet-stream"];

    public IReadOnlyList<Choice<MockResponseRule>> Rules { get; } =
    [
        new(MockResponseRule.First, "Always the selected first response"),
        new(MockResponseRule.Sequence, "Each response in turn"),
        new(MockResponseRule.ByHeader, "Chosen by the x-mock-response header"),
    ];

    public ObservableCollection<MockRouteViewModel> Routes { get; } = [];
    public ObservableCollection<MockLogEntryViewModel> Log { get; } = [];
    public ObservableCollection<ApiEnvironment> Environments => _owner.Environments;

    /// <summary>The collections to mock, as they were when the mock server was opened.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ApiCollection> Collections { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseAddress))]
    [NotifyPropertyChangedFor(nameof(ButtonLabel))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    [NotifyCanExecuteChangedFor(nameof(CopyAddressCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseInEnvironmentCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial MockRouteViewModel? SelectedRoute { get; set; }

    [ObservableProperty]
    public partial MockLogEntryViewModel? SelectedLogEntry { get; set; }

    [ObservableProperty]
    public partial int Port { get; set; } = 5050;

    [ObservableProperty]
    public partial bool UseFreePort { get; set; } = true;

    [ObservableProperty]
    public partial bool Cors { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariableSuggestions))]
    public partial ApiEnvironment? Environment { get; set; }

    [ObservableProperty]
    public partial string BaseUrlVariable { get; set; } = "baseUrl";

    [ObservableProperty]
    public partial ApiCollection? SourceCollection { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>What the route editor shows: "Responses" or "Conditions".</summary>
    [ObservableProperty]
    public partial string EditorSection { get; set; } = "Responses";

    /// <summary>The address requests go to while running, such as http://127.0.0.1:5050.</summary>
    public string BaseAddress => _server.BaseAddress ?? "";
    /// <summary>The API client's toolbar button: says when the server is running, and where.</summary>
    public string ButtonLabel => IsRunning ? "Mock :" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) : "Mock server";
    public string StateText => IsRunning ? "Running at" : "Stopped";

    /// <summary>baseUrl, and the variables of the chosen environment that hold an address.</summary>
    public IReadOnlyList<string> VariableSuggestions =>
        new[] { "baseUrl" }.Concat((Environment?.Variables ?? []).Select(variable => variable.Key.Trim()).Where(name => name.Contains("url", StringComparison.OrdinalIgnoreCase) || name.Contains("host", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Opens the mock server over the API client, reading its routes the first time.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        IsOpen = true;
        Collections = _owner.Collections.ToList();
        SourceCollection = _owner.SelectedNode?.Collection ?? (SourceCollection is { } current && Collections.Contains(current) ? current : Collections.FirstOrDefault());
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        IsOpen = false;
        await SaveNowAsync();
    }

    internal Task LoadAsync() => _loading ??= LoadDefinitionAsync();

    private async Task LoadDefinitionAsync()
    {
        try
        {
            _definition = await _store.ReadSettingsAsync<MockDefinition>(MockDefinition.FileName, _lifetime) ?? new MockDefinition();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Say("The mock routes could not be read: " + exception.Message);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        _applying = true;
        try
        {
            UseFreePort = _definition.Port == 0;
            if (_definition.Port is > 0 and <= 65535) Port = _definition.Port;
            Cors = _definition.Cors;
            BaseUrlVariable = _definition.BaseUrlVariable.Trim().Length > 0 ? _definition.BaseUrlVariable : "baseUrl";
            Environment = Environments.FirstOrDefault(environment => environment.Id.Length > 0 && environment.Id == _definition.EnvironmentId) ?? _owner.ActiveEnvironment;
            foreach (var route in _definition.Routes)
            {
                AddRoute(new MockRouteViewModel(route, _messenger));
            }
            SelectedRoute = Routes.FirstOrDefault();
        }
        finally
        {
            _applying = false;
        }
    }

    // ------------------------------------------------------------------ start and stop

    [RelayCommand]
    private async Task StartAsync()
    {
        await LoadAsync();
        if (IsRunning) return;
        _ui ??= SynchronizationContext.Current;
        var port = UseFreePort ? 0 : Port;
        if (port is < 0 or > 65535)
        {
            Say("Choose a port from 1 to 65535, or turn on Free port.");
            return;
        }
        Apply();
        try
        {
            _server.Start(port);
        }
        catch (SocketException exception)
        {
            Say(exception.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied
                ? $"Port {port} is in use or reserved. Choose another port, or turn on Free port."
                : $"The mock server could not start on port {port}: {exception.Message}");
            return;
        }
        _startedIn = _workspace;
        IsRunning = true;
        var routes = Routes.Count(route => route.Enabled);
        Say($"Mock server running at {BaseAddress} with {(routes == 1 ? "1 route" : routes + " routes")}. Only this computer can reach it.");
    }

    [RelayCommand]
    private Task StopAsync() => StopServerAsync("Mock server stopped.");

    private async Task StopServerAsync(string done)
    {
        var wasRunning = IsRunning;
        IsRunning = false;
        // Said before waiting for the connections to end: the port is free once the stop begins, and a start that
        // follows at once must not have its own message replaced by this one when the wait is over.
        if (wasRunning) Say(done);
        await _server.StopAsync();
    }

    /// <summary>The open solution's folder changed: a server started while the solution that closed was open is stopped.</summary>
    internal void WorkspaceChanged(string? directory)
    {
        _workspace = directory;
        if (!IsRunning || _startedIn is null || string.Equals(_startedIn, directory, StringComparison.OrdinalIgnoreCase)) return;
        StopServerAsync("Mock server stopped because the solution it was started with closed.").Forget(fault => Say("The mock server could not be stopped: " + fault.Message));
    }

    // ------------------------------------------------------------------ the address

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void CopyAddress() => _owner.CopyText(BaseAddress, "Copied " + BaseAddress);

    /// <summary>Points a variable of the chosen environment, baseUrl by default, at the running mock.</summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private async Task UseInEnvironmentAsync()
    {
        if (Environment is not { Id.Length: > 0 } environment)
        {
            Say("Choose an environment first. Its variable is set to the mock's address.");
            return;
        }
        var name = BaseUrlVariable.Trim();
        if (name.Length == 0 || name.Contains("{{", StringComparison.Ordinal) || name.Contains("}}", StringComparison.Ordinal))
        {
            Say("Type the name of the variable to set, such as baseUrl.");
            return;
        }
        var address = BaseAddress;
        KeyValue[] values = [new KeyValue(name, address)];
        StoreMerge.SetVariables(environment.Variables, values);
        foreach (var tab in _owner.Tabs) tab.PreviewVariables();
        Apply();
        if (await _owner.UpdateEnvironmentAsync(environment, variables => StoreMerge.SetVariables(variables, values)))
            Say($"{environment.Name} now sends {{{{{name}}}}} to {address}. Choose {environment.Name} as the API client's environment to use it.");
    }

    // ------------------------------------------------------------------ where routes come from

    /// <summary>One route per saved request of the chosen collection, with the response last received for it when its tab is open.</summary>
    [RelayCommand]
    private async Task MockCollectionAsync()
    {
        await LoadAsync();
        if (SourceCollection is not { } collection)
        {
            Say("Choose a collection to mock.");
            return;
        }
        var routes = MockRouteBuilder.FromCollection(collection, LastResponse);
        if (routes.Count == 0)
        {
            Say($"{collection.Name} has no saved requests to mock.");
            return;
        }
        if (!await ReplaceFromAsync(collection.Name))
        {
            return;
        }
        AddRoutes(routes);
        Say($"Added {Count(routes.Count)} from {collection.Name}. Requests with an open tab answer with their last response; the others with an empty 200 to fill in.");
    }

    /// <summary>One route per operation of the OpenAPI description kept with the chosen collection.</summary>
    [RelayCommand]
    private async Task MockFromOpenApiAsync()
    {
        await LoadAsync();
        if (SourceCollection is not { } collection)
        {
            Say("Choose a collection imported from an OpenAPI description.");
            return;
        }
        if (!collection.HasSpecification)
        {
            Say($"{collection.Name} was not imported from an OpenAPI description. Import the description with the import button in the sidebar, then choose its collection here.");
            return;
        }
        var warnings = new List<string>();
        List<MockRoute> routes;
        try
        {
            var specification = await _store.LoadSpecificationAsync(collection.Id, _lifetime);
            if (specification is null)
            {
                Say($"The OpenAPI description of {collection.Name} is no longer on disk. Import it again.");
                return;
            }
            routes = await Task.Run(() => MockRouteBuilder.FromOpenApi(StructuredText.Parse(specification), warnings), _lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            Say("The OpenAPI description could not be read: " + exception.Message);
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (routes.Count == 0)
        {
            Say(string.Join(" ", warnings.DefaultIfEmpty("The description has no operations.")));
            return;
        }
        var source = routes[0].Source;
        if (!await ReplaceFromAsync(source)) return;
        AddRoutes(routes);
        Say($"Added {Count(routes.Count)} from the OpenAPI description. Routes with several responses answer with the first success; send x-mock-response: 404 (or a response's name) for another." + (warnings.Count > 0 ? " " + string.Join(" ", warnings) : ""));
    }

    private static string Count(int routes) => routes == 1 ? "1 route" : routes + " routes";

    // Routes made from the same source earlier are replaced, after asking; routes added by hand stay.
    private async Task<bool> ReplaceFromAsync(string source)
    {
        var earlier = Routes.Where(route => route.Source == source).ToList();
        if (earlier.Count == 0) return true;
        if (!await _owner.ConfirmAsync("Replace mock routes", $"Replace the {Count(earlier.Count)} made from {source} earlier, and any edits to them? Other routes stay.")) return false;
        foreach (var route in earlier) RemoveRoute(route);
        return true;
    }

    private MockResponse? LastResponse(ApiRequest request)
    {
        var tab = _owner.Tabs.FirstOrDefault(tab => tab.SavedRequestId == request.Id && tab.CollectionId == SourceCollection?.Id);
        if (tab?.Response?.Response is not { } response) return null;
        var contentType = response.Headers.FirstOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value ?? response.MediaType ?? "";
        return new MockResponse { Name = "Last response", StatusCode = response.StatusCode, ContentType = contentType, Body = response.Text };
    }

    private void AddRoutes(IEnumerable<MockRoute> routes)
    {
        MockRouteViewModel? first = null;
        foreach (var route in routes)
        {
            var added = new MockRouteViewModel(route, _messenger);
            AddRoute(added);
            first ??= added;
        }
        SelectedRoute = first ?? SelectedRoute;
        RoutesChanged(immediately: true);
    }

    // ------------------------------------------------------------------ editing routes

    [RelayCommand]
    private async Task NewRouteAsync()
    {
        await LoadAsync();
        var route = new MockRouteViewModel(
            new MockRoute
            {
                Method = "GET",
                Path = "/items/{id}",
                Responses = [new MockResponse { Name = "OK", StatusCode = 200, ContentType = "application/json", Body = "{\n  \"id\": \"{{id}}\"\n}" }],
            },
            _messenger);
        AddRoute(route);
        SelectedRoute = route;
        RoutesChanged(immediately: true);
    }

    [RelayCommand]
    private void DuplicateRoute(MockRouteViewModel? route)
    {
        route ??= SelectedRoute;
        if (route is null) return;
        var copy = route.ToModel();
        copy.Id = ApiRequest.NewId();
        copy.Source = "";
        var added = new MockRouteViewModel(copy, _messenger);
        Routes.Insert(Routes.IndexOf(route) + 1, added);
        SelectedRoute = added;
        RoutesChanged(immediately: true);
    }

    [RelayCommand]
    private void DeleteRoute(MockRouteViewModel? route)
    {
        route ??= SelectedRoute;
        if (route is null) return;
        var index = Routes.IndexOf(route);
        RemoveRoute(route);
        SelectedRoute = Routes.ElementAtOrDefault(Math.Min(index, Routes.Count - 1));
        RoutesChanged(immediately: true);
    }

    [RelayCommand]
    private void AddResponse()
    {
        if (SelectedRoute is not { } route) return;
        var response = new MockResponseViewModel(
            new MockResponse { Name = "Not found", StatusCode = 404, ContentType = "application/json", Body = "{\n  \"error\": \"Not found\"\n}" },
            _messenger);
        route.Add(response);
        route.SelectedResponse = response;
        if (route.Rule == MockResponseRule.First) route.Rule = MockResponseRule.ByHeader;
        RoutesChanged(immediately: true);
    }

    [RelayCommand]
    private void RemoveResponse()
    {
        if (SelectedRoute is not { SelectedResponse: { } response } route || route.Responses.Count <= 1) return;
        route.Remove(response);
    }

    [RelayCommand]
    private void ClearLog()
    {
        Log.Clear();
        SelectedLogEntry = null;
    }

    private void AddRoute(MockRouteViewModel route)
    {
        Routes.Add(route);
    }

    private void RemoveRoute(MockRouteViewModel route)
    {
        Routes.Remove(route);
        route.Dispose();
    }

    partial void OnPortChanged(int value) => SettingsChanged();
    partial void OnUseFreePortChanged(bool value) => SettingsChanged();
    partial void OnCorsChanged(bool value) => RoutesChanged(immediately: true);
    partial void OnEnvironmentChanged(ApiEnvironment? value) => RoutesChanged(immediately: true);
    partial void OnBaseUrlVariableChanged(string value) => SettingsChanged();

    private void SettingsChanged()
    {
        if (!_applying)
        {
            ScheduleSave(TimeSpan.FromMilliseconds(400), apply: false);
        }
    }

    /// <summary>
    /// Adding, removing or switching reaches the running server and the file at once. Typing, in a body or a path,
    /// reaches both once it pauses, so a keystroke never copies every route.
    /// </summary>
    private void RoutesChanged(bool immediately)
    {
        if (_applying) return;
        if (immediately && IsRunning) Apply();
        ScheduleSave(immediately ? TimeSpan.Zero : TimeSpan.FromMilliseconds(400), apply: !immediately);
    }

    private void Apply() => _server.Configure(ToDefinition(), Environment?.Variables);

    internal MockDefinition ToDefinition()
    {
        var definition = ApiJson.Clone(_definition);
        definition.Port = UseFreePort ? 0 : Port;
        definition.Cors = Cors;
        definition.EnvironmentId = Environment is { Id.Length: > 0 } environment ? environment.Id : null;
        definition.BaseUrlVariable = BaseUrlVariable.Trim();
        definition.Routes = Routes.Select(route => route.ToModel()).ToList();
        return definition;
    }

    private void ScheduleSave(TimeSpan delay, bool apply)
    {
        if (_loading is not { IsCompleted: true } || _lifetime.IsCancellationRequested) return;
        _pendingSave?.Cancel();
        _pendingSave?.Dispose();
        var pending = _pendingSave = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        SaveLaterAsync(delay, apply, pending.Token).Forget(fault => Say("The mock routes could not be saved: " + fault.Message));
    }

    private async Task SaveLaterAsync(TimeSpan delay, bool apply, CancellationToken cancellationToken)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var definition = ToDefinition();
        if (apply && IsRunning) _server.Configure(definition, Environment?.Variables);
        await SaveAsync(definition, cancellationToken);
    }

    internal async Task SaveNowAsync()
    {
        if (_loading is not { IsCompleted: true } || _lifetime.IsCancellationRequested) return;
        _pendingSave?.Cancel();
        var definition = ToDefinition();
        if (IsRunning) _server.Configure(definition, Environment?.Variables);
        await SaveAsync(definition, _lifetime);
    }

    private async Task SaveAsync(MockDefinition definition, CancellationToken cancellationToken)
    {
        try
        {
            await _store.WriteSettingsAsync(MockDefinition.FileName, definition, cancellationToken);
            _definition = definition;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Say("The mock routes could not be saved: " + exception.Message);
        }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------------ the log

    // Raised on a pool thread by the server; the log is changed on the thread the server was started on.
    private void Received(MockLogEntry entry)
    {
        if (_ui is { } ui)
        {
            ui.Post(
                static state =>
                {
                    var (model, received) = ((MockServerViewModel, MockLogEntry))state!;
                    model.AddToLog(received);
                },
                (this, entry));
        }
        else
        {
            AddToLog(entry);
        }
    }

    // Locked as well, for a context that posts to the thread pool, as test runners do.
    private void AddToLog(MockLogEntry entry)
    {
        lock (Log)
        {
            Log.Insert(0, new MockLogEntryViewModel(entry));
            while (Log.Count > LogLimit) Log.RemoveAt(Log.Count - 1);
        }
    }

    private void Say(string status)
    {
        Status = status;
        _owner.Report(status);
    }
}
