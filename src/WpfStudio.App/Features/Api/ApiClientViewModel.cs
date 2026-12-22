using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Streams;
using WpfStudio.Api.Testing;
using WpfStudio.Contracts;
using WpfStudio.Core.Net;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The API client: collections of saved requests, request tabs, environments, history, tests and captures, collection
/// runs, and C# model generation. It sends through the proxy in Settings › Network unless a collection or request
/// chooses another.
/// </summary>
public sealed partial class ApiClientViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly ApiEnvironment NoEnvironment = new() { Id = "", Name = "No environment" };
    private readonly ApiStore _store;
    private readonly IFileDialogService _files;
    private readonly IUserDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly IDesktopService? _desktop;
    private readonly StudioWebProxy _proxy;
    private readonly ILogger<ApiClientViewModel> _logger;
    private readonly TimeProvider _time;
    private readonly IMessenger _messenger;
    private readonly List<ApiCollection> _collections = [];
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _sessionSave;

    // Kept as a field so DisposeAsync and SetWorkspace can skip lazy construction when never opened.
    private MockServerViewModel? _mockServer;
    private Task _initialization = Task.CompletedTask;
    private bool _initialized;
    private bool _restoring;
    private bool _disposed;
    private Action<string>? _openFile;

    /// <param name="desktop">Opens the browser for an OAuth sign-in; without it only the grants that need no browser work.</param>
    /// <param name="workspace">The language worker, which finds the requests in the solution's code; without it Find in solution is off.</param>
    public ApiClientViewModel(
        ApiStore store,
        StudioWebProxy proxy,
        IFileDialogService files,
        IUserDialogService dialogs,
        IClipboardService clipboard,
        IDesktopService? desktop = null,
        WorkspaceClient? workspace = null,
        ILogger<ApiClientViewModel>? logger = null,
        TimeProvider? time = null,
        IMessenger? messenger = null)
    {
        _store = store;
        _proxy = proxy;
        _files = files;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _desktop = desktop;
        _logger = logger ?? NullLogger<ApiClientViewModel>.Instance;
        _time = time ?? TimeProvider.System;
        _messenger = messenger ?? new WeakReferenceMessenger();
        Sender = new ApiSender(() => _proxy.Current, _time);
        CodeGenerator = new ApiCodeGeneratorViewModel(this, store, files, clipboard);
        CodeSearch = new ApiCodeRequestsViewModel(this, workspace is null ? null : workspace.FindHttpCallsAsync);
        ResponseHistory = new ResponseHistoryStore(Path.Combine(store.Directory, "responses"), null);
        Environments.Add(NoEnvironment);
        ActiveEnvironment = NoEnvironment;
        UpdateProxySummary();
        _proxy.Changed += ProxySettingsChanged;
    }

    internal IMessenger Messenger => _messenger;

    public ApiSender Sender { get; }

    public ApiCodeGeneratorViewModel CodeGenerator { get; }

    public ObservableCollection<ApiTreeNode> Tree { get; } = [];

    public ObservableCollection<ApiRequestTabViewModel> Tabs { get; } = [];

    public ObservableCollection<ApiEnvironment> Environments { get; } = [];

    public ObservableCollection<HistoryEntry> History { get; } = [];

    public IReadOnlyList<ApiCollection> Collections => _collections;

    [ObservableProperty]
    public partial ApiTreeNode? SelectedNode { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial ApiRequestTabViewModel? SelectedTab { get; set; }

    [ObservableProperty]
    public partial ApiEnvironment ActiveEnvironment { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Import an OpenAPI document or a Postman collection, or start a new request.";

    [ObservableProperty]
    public partial string SidebarView { get; set; } = "Collections";

    [ObservableProperty]
    public partial EnvironmentsEditorViewModel? EnvironmentsEditor { get; set; }

    [ObservableProperty]
    public partial CollectionSettingsViewModel? CollectionSettings { get; set; }

    [ObservableProperty]
    public partial SaveRequestViewModel? SaveDialog { get; set; }

    /// <summary>The collection runner, while it is open.</summary>
    [ObservableProperty]
    public partial ApiRunnerViewModel? Runner { get; set; }

    [ObservableProperty]
    public partial bool HasTabs { get; private set; }

    [ObservableProperty]
    public partial bool HasCollections { get; private set; }

    [ObservableProperty]
    public partial string ProxySummary { get; private set; } = "";

    /// <summary>Canned responses on 127.0.0.1 for the application being written. Made when first asked for, and stopped when disposed.</summary>
    public MockServerViewModel MockServer => _mockServer ??= new MockServerViewModel(this, _store, _lifetime.Token);

    /// <summary>The environment requests use, or null for none.</summary>
    internal ApiEnvironment? CurrentEnvironment => ActiveEnvironment is { Id.Length: > 0 } environment
        ? environment
        : null;

    /// <summary>The folder model files are offered to be saved in: the open solution's.</summary>
    public string? WorkspaceDirectory { get; private set; }

    /// <summary>Connects the client to the shell, which opens files in editors, at a line when <paramref name="openAt"/> is given.</summary>
    public void Attach(Action<string> openFile, Action<string, int, int>? openAt = null)
    {
        _openFile = openFile;
        _openAt = openAt;
    }

    public void SetWorkspace(WorkspaceSnapshot? workspace)
    {
        WorkspaceDirectory = workspace is null ? null : Path.GetDirectoryName(workspace.Path);
        _mockServer?.WorkspaceChanged(WorkspaceDirectory);
        CodeGenerator.WorkspaceChanged(workspace);
        WorkspaceChangedForStreams(workspace);
    }

    internal void OpenFile(string path)
    {
        _openFile?.Invoke(path);
    }

    // ------------------------------------------------------------------ start and stop

    /// <summary>Loads collections, environments, history, and the tabs that were open; the first call does the work, later ones wait for it.</summary>
    [RelayCommand]
    public Task InitializeAsync()
    {
        if (_initialized)
        {
            return _initialization;
        }

        _initialized = true;
        return _initialization = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var token = _lifetime.Token;
        _restoring = true;
        try
        {
            UpdateProxySummary();
            _collections.AddRange(await _store.LoadCollectionsAsync(token));
            var environments = await _store.LoadEnvironmentsAsync(token);
            foreach (var environment in environments.Environments)
            {
                Environments.Add(environment);
            }

            ActiveEnvironment = Environments.FirstOrDefault(environment => environment.Id.Length > 0 && environment.Id == environments.ActiveEnvironmentId)
                ?? NoEnvironment;
            foreach (var entry in await _store.LoadHistoryAsync(token))
            {
                History.Add(entry);
            }

            RebuildTree();
            var session = await _store.LoadSessionAsync(token);
            foreach (var tab in session.Tabs)
            {
                // A saved request deleted since is reopened as a draft rather than lost.
                var collection = FindCollection(tab.CollectionId);
                var saved = tab.SavedRequestId is null
                    ? null
                    : collection?.AllRequests().FirstOrDefault(entry => entry.Request.Id == tab.SavedRequestId).Request;
                Tabs.Add(new ApiRequestTabViewModel(
                    this,
                    tab.Request,
                    collection?.Id,
                    saved?.Id,
                    tab.IsDirty || (saved is null && tab.SavedRequestId is not null)));
            }

            SelectedTab = Tabs.ElementAtOrDefault(Math.Clamp(session.SelectedIndex, 0, Math.Max(0, Tabs.Count - 1)));
        }
        finally
        {
            _restoring = false;
        }

        SyncPresenceFlags();
        if (_store.Problems.Count > 0)
        {
            Status = string.Join(" ", _store.Problems);
        }
        else if (_collections.Count > 0)
        {
            Status = _collections.Count == 1 ? "1 collection" : _collections.Count + " collections";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _proxy.Changed -= ProxySettingsChanged;
        _sessionSave?.Cancel();
        _sessionSave?.Dispose();
        _sessionSave = null;
        if (_initialized)
        {
            try
            {
                await _initialization;
                await SaveSessionNowAsync(CancellationToken.None);
                await CodeGenerator.SaveOptionsAsync();
                foreach (var tab in Tabs)
                {
                    await tab.Stream.CloseAsync();
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                _logger.LogWarning(exception, "Failed to flush API client state during shutdown");
            }
        }

        foreach (var tab in Tabs)
        {
            tab.Dispose();
        }

        if (Runner is { } runner)
        {
            runner.RunCancelCommand.Execute(null);
            Runner = null;
            runner.Dispose();
        }

        CodeGenerator.Dispose();
        _lifetime.Cancel();
        _mockServer?.Dispose();
        Sender.Dispose();
        _lifetime.Dispose();
    }

    private void ProxySettingsChanged(ProxyConfiguration configuration)
    {
        UpdateProxySummary();
        _messenger.Send(new ApiProxyConfigurationChangedMessage());
    }

    private void UpdateProxySummary()
    {
        ProxySummary = "Settings › Network: " + _proxy.Current.Describe();
    }

    private void SyncPresenceFlags()
    {
        HasTabs = Tabs.Count > 0;
        HasCollections = _collections.Count > 0;
    }

    internal void Report(string status)
    {
        Status = status;
    }

    // ------------------------------------------------------------------ tabs

    partial void OnSelectedTabChanged(ApiRequestTabViewModel? value)
    {
        ScheduleSessionSave();
    }

    partial void OnSelectedNodeChanged(ApiTreeNode? value)
    {
        if (value?.Request is { } request
            && Tabs.FirstOrDefault(tab => tab.SavedRequestId == request.Id && tab.CollectionId == value.Collection.Id) is { } open)
        {
            SelectedTab = open;
        }
    }

    partial void OnActiveEnvironmentChanged(ApiEnvironment value)
    {
        // The combo box clears its selection while its list is replaced; requests then use no environment, not a missing one.
        if (value is null)
        {
            ActiveEnvironment = NoEnvironment;
            return;
        }

        _messenger.Send(new ApiEnvironmentChangedMessage());
        if (_initialized && !_restoring)
        {
            var active = value.Id.Length == 0 ? null : value.Id;
            _store.UpdateEnvironmentsAsync(
                    file =>
                    {
                        var changed = file.ActiveEnvironmentId != active;
                        file.ActiveEnvironmentId = active;
                        return changed;
                    },
                    _lifetime.Token)
                .Forget(fault => Report("Environments could not be saved: " + fault.Message));
        }
    }

    partial void OnFilterChanged(string value)
    {
        var trimmed = value.Trim();
        foreach (var node in Tree)
        {
            node.ApplyFilter(trimmed);
        }
    }

    [RelayCommand]
    private void NewRequest()
    {
        var request = new ApiRequest { Name = "Untitled request" };
        // Started from a collection: it inherits that collection's variables and sign-in when sent.
        var collection = SelectedNode?.Collection;
        Open(new ApiRequestTabViewModel(this, request, collection?.Id, null, isDirty: false));
        Status = collection is null
            ? "New request. Save it to a collection to keep it."
            : $"New request using {collection.Name}'s variables. Save it to keep it.";
    }

    internal void Open(ApiRequestTabViewModel tab)
    {
        Tabs.Add(tab);
        SelectedTab = tab;
        HasTabs = Tabs.Count > 0;
        ScheduleSessionSave();
    }

    [RelayCommand]
    private async Task CloseTabAsync(ApiRequestTabViewModel? tab)
    {
        if (tab is null)
        {
            return;
        }

        if (tab.IsDirty)
        {
            var decision = await _dialogs.AskSaveAsync(tab.Name.Length > 0 ? tab.Name : "Untitled request");
            if (decision == SaveDecision.Cancel)
            {
                return;
            }

            if (decision == SaveDecision.Save && !await SaveTabAsync(tab, saveAs: false))
            {
                return;
            }
        }

        tab.SendCancelCommand.Execute(null);
        CloseAndDisposeTabAsync(tab).Forget(fault => Report("The connection could not be closed: " + fault.Message));
        var index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (ReferenceEquals(SelectedTab, tab) || SelectedTab is null)
        {
            SelectedTab = Tabs.ElementAtOrDefault(Math.Min(index, Tabs.Count - 1));
        }

        HasTabs = Tabs.Count > 0;
        ScheduleSessionSave();
    }

    private static async Task CloseAndDisposeTabAsync(ApiRequestTabViewModel tab)
    {
        try
        {
            await tab.Stream.CloseAsync();
        }
        finally
        {
            tab.Dispose();
        }
    }

    internal void TabEdited(ApiRequestTabViewModel tab)
    {
        ScheduleSessionSave();
    }

    // ------------------------------------------------------------------ sending

    internal async Task SendAsync(ApiRequestTabViewModel tab, CancellationToken cancellationToken)
    {
        var request = tab.ToModel();
        var collection = FindCollection(tab.CollectionId);
        var environment = CurrentEnvironment;
        // The sender renews OAuth tokens on what it is given, off this thread: it gets copies, and new tokens are copied back.
        var sent = collection is null ? null : ApiJson.Clone(collection);
        // The token objects, not their text: a renewal can return the same access token with a new refresh token or expiry.
        var requestToken = request.Auth.OAuth?.Token;
        var collectionToken = sent?.Auth.OAuth?.Token;
        tab.History.ClearVerdict();
        if (tab.IsWebSocket)
        {
            await ConnectWebSocketAsync(tab, request, collection, sent, environment, requestToken, collectionToken, cancellationToken);
            return;
        }

        if (tab.BodyEditor.HasGrpcBody)
        {
            await tab.Stream.EndConnectionAsync(quiet: true);
            await SendGrpcAsync(tab, request, collection, sent, environment, requestToken, collectionToken, cancellationToken);
            return;
        }

        await tab.Stream.EndConnectionAsync(quiet: true);
        Status = $"Sending {request.Method} {request.Url}…";
        var (response, whole) = await SendAndShowAsync(tab, request, collection, sent, environment, cancellationToken);
        if (whole && response is not null)
        {
            await RecordResponseAsync(tab, request, response, sent, environment);
        }

        if (_lifetime.IsCancellationRequested)
        {
            return;
        }

        await KeepRenewedTokensAsync(tab, request, requestToken, collection, sent, collectionToken);
        History.Insert(0, new HistoryEntry
        {
            Request = request,
            CollectionId = collection?.Id,
            StatusCode = response?.StatusCode,
            ElapsedMilliseconds = response?.ElapsedMilliseconds ?? 0,
        });
        while (History.Count > ApiStore.HistoryLimit)
        {
            History.RemoveAt(History.Count - 1);
        }

        await SaveQuietlyAsync(() => _store.SaveHistoryAsync(History, _lifetime.Token), "History");
    }

    private async Task<(ApiResponse? Response, bool Whole)> SendAndShowAsync(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        ApiCollection? collection,
        ApiCollection? sent,
        ApiEnvironment? environment,
        CancellationToken cancellationToken)
    {
        ApiResponse? response = null;
        var whole = false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            response = await SendShowingEventsAsync(tab, request, sent, environment, linked.Token);
            if (response is null)
            {
                return (null, false);
            }

            if (SseReader.IsEventStream(response.MediaType))
            {
                EventStreamEnded(tab, response);
                return (response, false);
            }

            var checks = request.Tests.Count == 0 && request.Captures.Count == 0
                ? ChecksOutcome.Empty
                : await Task.Run(
                    () => ResponseChecks.Evaluate(request, response, new VariableResolver(sent?.Variables, environment?.Variables)),
                    linked.Token);
            checks = await StoreCapturesAsync(checks, collection, environment);
            whole = true;
            tab.ShowResponse(ApiResponseViewModel.From(response), checks);
            Status = $"{response.StatusCode} {response.ReasonPhrase} in {response.ElapsedMilliseconds:N0} ms · {ApiResponseViewModel.FormatSize(response.Body.LongLength)}"
                + (checks.Tests.Count > 0 ? " · " + checks.Summary : "");
            var received = response;
            tab.Checks.ShowTargets(await Task.Run(() => ResponseTargets.From(received), CancellationToken.None));
        }
        catch (ApiRequestException exception)
        {
            tab.Response = ApiResponseViewModel.Failed(exception.Message);
            Status = "The request failed: " + exception.Message;
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            tab.Response = ApiResponseViewModel.Failed("Cancelled before a response arrived.");
            Status = "Request cancelled";
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            tab.Response = ApiResponseViewModel.Failed(exception.Message);
            Status = "The request failed: " + exception.Message;
        }

        return (response, whole);
    }

    private async Task<ChecksOutcome> StoreCapturesAsync(
        ChecksOutcome checks,
        ApiCollection? collection,
        ApiEnvironment? environment)
    {
        if (!checks.Captures.Any(capture => capture.Captured))
        {
            return checks;
        }

        var target = environment?.Variables ?? collection?.Variables;
        if (target is null)
        {
            Report("Values were captured but not stored: choose an environment or save the request to a collection first.");
            return checks;
        }

        var captures = ResponseChecks.Apply(checks.Captures, target, out var changed);
        if (changed)
        {
            var names = captures
                .Where(capture => capture.Captured)
                .Select(capture => capture.Capture.Variable.Trim())
                .ToHashSet(StringComparer.Ordinal);
            var values = target
                .Where(variable => names.Contains(variable.Key.Trim()))
                .Select(ApiJson.Clone)
                .ToList();
            if (environment is not null)
            {
                await UpdateEnvironmentAsync(environment, variables => StoreMerge.SetVariables(variables, values));
            }
            else
            {
                await UpdateCollectionAsync(collection!, saved => StoreMerge.SetVariables(saved.Variables, values));
            }

            _messenger.Send(new ApiEnvironmentChangedMessage());
        }

        return checks with { Captures = captures };
    }

    private async Task KeepRenewedTokensAsync(
        ApiRequestTabViewModel tab,
        ApiRequest request,
        OAuthToken? requestToken,
        ApiCollection? collection,
        ApiCollection? sent,
        OAuthToken? collectionToken)
    {
        if (request.Auth.OAuth?.Token is { } token && !ReferenceEquals(token, requestToken))
        {
            tab.Auth.TokenRenewed(ApiJson.Clone(token));
            if (collection is not null && tab.SavedRequestId is { } id && StoreMerge.SetRequestToken(collection, id, token))
            {
                await UpdateCollectionAsync(collection, saved => StoreMerge.SetRequestToken(saved, id, token));
            }

            ScheduleSessionSave();
        }

        if (collection is not null
            && sent?.Auth.OAuth?.Token is { } renewed
            && !ReferenceEquals(renewed, collectionToken)
            && StoreMerge.SetCollectionToken(collection, renewed))
        {
            await UpdateCollectionAsync(collection, saved => StoreMerge.SetCollectionToken(saved, renewed));
        }
    }

    internal void CopyCurl(ApiRequestTabViewModel tab)
    {
        if (tab.BodyEditor.HasGrpcBody)
        {
            CopyGrpcurl(tab, includeCredentials: true);
            return;
        }

        try
        {
            var command = CurlExporter.Export(tab.ToModel(), FindCollection(tab.CollectionId), CurrentEnvironment);
            Status = _clipboard.TrySetText(command)
                ? "Copied as a curl command, with variables filled in"
                : "Another application is using the clipboard. Try again.";
        }
        catch (ApiRequestException exception)
        {
            Status = exception.Message;
        }
    }

    [RelayCommand]
    private void CopyResponse()
    {
        if (SelectedTab?.Response is not { } response)
        {
            return;
        }

        Status = _clipboard.TrySetText(response.Body)
            ? "Response body copied"
            : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand]
    private async Task SaveResponseAsync()
    {
        if (SelectedTab?.Response?.Response is not { } response)
        {
            return;
        }

        var path = await _files.SaveFileAsync("Save the response body", "All files (*.*)|*.*", SelectedTab.Response.SuggestedFileName);
        if (path is null)
        {
            return;
        }

        try
        {
            await File.WriteAllBytesAsync(path, response.Body, _lifetime.Token);
            Status = "Saved the response to " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = "The response could not be saved: " + exception.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private void ClearCookies()
    {
        Sender.ClearCookies();
        Status = "Cookies cleared. The next requests start without any.";
    }

    // ------------------------------------------------------------------ history

    [RelayCommand]
    private void OpenHistory(HistoryEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        var request = ApiJson.Clone(entry.Request);
        request.Id = ApiRequest.NewId();
        Open(new ApiRequestTabViewModel(this, request, FindCollection(entry.CollectionId)?.Id, null, isDirty: false));
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (History.Count == 0
            || !await _dialogs.ConfirmAsync("Clear history", "Forget every request sent so far? Saved requests stay."))
        {
            return;
        }

        History.Clear();
        await SaveQuietlyAsync(() => _store.SaveHistoryAsync(History, _lifetime.Token), "History");
    }

    // ------------------------------------------------------------------ persistence

    private void ScheduleSessionSave()
    {
        if (!_initialized || _restoring || _disposed)
        {
            return;
        }

        _sessionSave?.Cancel();
        _sessionSave?.Dispose();
        var pending = _sessionSave = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SaveSessionLaterAsync(pending.Token).Forget(fault => Report("Open tabs could not be saved: " + fault.Message));
    }

    private async Task SaveSessionLaterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(800), _time, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await SaveSessionNowAsync(cancellationToken);
    }

    private Task SaveSessionNowAsync(CancellationToken cancellationToken)
    {
        var session = new SessionFile
        {
            Tabs = Tabs
                .Select(tab => new SessionTab
                {
                    Request = tab.ToModel(),
                    CollectionId = tab.CollectionId,
                    SavedRequestId = tab.SavedRequestId,
                    IsDirty = tab.IsDirty,
                })
                .ToList(),
            SelectedIndex = SelectedTab is null ? 0 : Math.Max(0, Tabs.IndexOf(SelectedTab)),
        };
        return _store.SaveSessionAsync(session, cancellationToken);
    }

    internal Task SaveEnvironmentsAsync() => _store.SaveEnvironmentsAsync(
        new EnvironmentFile
        {
            Environments = Environments.Where(environment => environment.Id.Length > 0).ToList(),
            ActiveEnvironmentId = ActiveEnvironment.Id.Length == 0 ? null : ActiveEnvironment.Id,
        },
        _lifetime.Token);

    internal async Task<bool> UpdateCollectionAsync(ApiCollection collection, Func<ApiCollection, bool> change)
    {
        var applied = false;
        if (!_collections.Contains(collection)
            || !await SaveQuietlyAsync(
                async () => applied = await _store.UpdateCollectionAsync(collection.Id, change, _lifetime.Token),
                collection.Name))
        {
            return false;
        }

        if (!applied)
        {
            Status = $"{collection.Name} was not saved: its file was removed or can no longer be read, so the new value is kept only until WpfStudio closes.";
        }

        return applied;
    }

    internal async Task<bool> UpdateEnvironmentAsync(ApiEnvironment environment, Func<List<KeyValue>, bool> change)
    {
        var applied = false;
        if (!await SaveQuietlyAsync(
                async () => applied = await _store.UpdateEnvironmentsAsync(
                    file => file.Environments.FirstOrDefault(saved => saved.Id == environment.Id) is { } saved
                        && change(saved.Variables),
                    _lifetime.Token),
                "Environments"))
        {
            return false;
        }

        if (!applied)
        {
            Status = "Environments were not saved: the file can no longer be read, so the new value is kept only until WpfStudio closes.";
        }

        return applied;
    }

    private async Task<bool> SaveQuietlyAsync(Func<Task> save, string what)
    {
        try
        {
            await save();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"{what} could not be saved: {exception.Message}";
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    internal async Task<string?> PickFileAsync(string title) =>
        await _files.OpenFileAsync(title, "All files (*.*)|*.*");

    internal Task<bool> ConfirmAsync(string title, string message) =>
        _dialogs.ConfirmAsync(title, message);
}
