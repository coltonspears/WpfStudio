using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Api.Testing;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One open request tab: identity, URL/Params synchronization, composed editors, response panel, and send actions.
/// Sub-editor and client updates arrive via <see cref="RequestTabSubscriptions"/> over <see cref="IMessenger"/>.
/// </summary>
public sealed partial class ApiRequestTabViewModel : ObservableObject, IDisposable
{
    public const string ParamsSection = "Params";
    public const string HeadersSection = "Headers";
    public const string BodySection = "Body";
    public const string AuthSection = "Auth";
    public const string ProxySection = "Proxy";
    public const string SettingsSection = "Settings";
    public const string DocsSection = "Docs";
    public const string TestsSection = "Tests";
    public const string HistorySection = "History";
    public const string StreamSection = "Stream";
    public const string GrpcMethodLabel = "GRPC";

    private readonly ApiClientViewModel _owner;
    private readonly IMessenger _messenger;
    private readonly RequestTabSubscriptions _subscriptions;
    private string _address = "";
    private bool _synchronizing;
    private bool _loading;

    internal ApiRequestTabViewModel(
        ApiClientViewModel owner,
        ApiRequest request,
        string? collectionId,
        string? savedRequestId,
        bool isDirty)
    {
        _owner = owner;
        _messenger = owner.Messenger;
        Query = new KeyValueTableViewModel("Parameter", "Value", messenger: _messenger, role: KeyValueTableRole.Query);
        PathParameters = new KeyValueTableViewModel("Name", "Value", messenger: _messenger, role: KeyValueTableRole.PathParameters);
        Headers = new KeyValueTableViewModel("Header", "Value", messenger: _messenger, role: KeyValueTableRole.Headers);
        Auth = new AuthEditorViewModel(
            allowInherit: true,
            (settings, cancellationToken) => owner.RequestTokenAsync(this, settings, cancellationToken),
            _messenger);
        Checks = new ChecksEditorViewModel(_messenger);
        Proxy = new ProxyEditorViewModel(forRequest: true, _messenger);
        BodyEditor = new RequestBodyViewModel(owner, this, _messenger);
        Settings = new RequestSettingsViewModel(_messenger);
        History = new ApiHistoryViewModel(owner, this);
        Stream = new ApiStreamViewModel(owner, this);
        _subscriptions = new RequestTabSubscriptions(this, _messenger);
        Load(request, collectionId, savedRequestId);
        IsDirty = isDirty;
        _subscriptions.Start();
    }

    public string TabId { get; } = ApiRequest.NewId();

    public KeyValueTableViewModel Query { get; }

    public KeyValueTableViewModel PathParameters { get; }

    public KeyValueTableViewModel Headers { get; }

    public AuthEditorViewModel Auth { get; }

    public ChecksEditorViewModel Checks { get; }

    public ProxyEditorViewModel Proxy { get; }

    public RequestBodyViewModel BodyEditor { get; }

    public RequestSettingsViewModel Settings { get; }

    public ApiHistoryViewModel History { get; }

    public ApiStreamViewModel Stream { get; }

    public IReadOnlyList<string> Methods => ApiRequestBuilder.Methods;

    public string? RequestSchema { get; internal set; }

    public string? ResponseSchema { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Method { get; set; } = "GET";

    [ObservableProperty]
    public partial string UrlText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial bool IsDirty { get; set; }

    [ObservableProperty]
    public partial string Section { get; set; } = ParamsSection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowResponsePanel))]
    public partial string ResponseSection { get; set; } = "Body";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResponse))]
    [NotifyPropertyChangedFor(nameof(ShowResponsePanel))]
    public partial ApiResponseViewModel? Response { get; set; }

    [ObservableProperty]
    public partial string? CollectionId { get; set; }

    [ObservableProperty]
    public partial string? SavedRequestId { get; set; }

    [ObservableProperty]
    public partial string CollectionName { get; private set; } = "Not saved to a collection";

    [ObservableProperty]
    public partial string Location { get; private set; } = "";

    [ObservableProperty]
    public partial string UrlPreview { get; set; } = "";

    [ObservableProperty]
    public partial string MissingVariables { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCode))]
    [NotifyPropertyChangedFor(nameof(CodeToolTip))]
    public partial CodeLink? Code { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SendLabel))]
    public partial bool IsWebSocket { get; private set; }

    [ObservableProperty]
    public partial string SendToolTip { get; private set; } = "Send (Ctrl+Enter)";

    public string Title => (Name.Length > 0 ? Name : "Untitled request") + (IsDirty ? " •" : "");

    public bool HasResponse => Response is not null;

    public bool HasCode => Code is not null;

    public string CodeToolTip => RequestTabMapper.FormatCodeToolTip(Code);

    public string SendLabel => IsWebSocket ? "Connect" : "Send";

    public bool ShowResponsePanel => HasResponse || ResponseSection is HistorySection or StreamSection;

    public void Dispose()
    {
        _subscriptions.Dispose();
        BodyEditor.Dispose();
        Query.Dispose();
        PathParameters.Dispose();
        Headers.Dispose();
        BodyEditor.Form.Dispose();
        Checks.Dispose();
    }

    public ApiRequest ToModel() => RequestTabMapper.ToModel(this, _address);

    internal void MarkSaved(string collectionId, string requestId)
    {
        CollectionId = collectionId;
        SavedRequestId = requestId;
        IsDirty = false;
        History.Reset();
    }

    internal void PreviewVariables()
    {
        var preview = VariablePreview.For(UrlText, _owner.FindCollection(CollectionId), _owner.CurrentEnvironment);
        UrlPreview = preview?.Text ?? "";
        MissingVariables = preview is { Missing.Count: > 0 }
            ? "Not defined: " + string.Join(", ", preview.Missing)
            : "";
        SyncSendKind();
    }

    internal void ShowResponse(ApiResponseViewModel response, ChecksOutcome checks)
    {
        response.Checks = checks;
        Checks.ShowResults(checks);
        Response = response;
        if (checks.Tests.Count > 0 && checks.Failed > 0)
        {
            ResponseSection = TestsSection;
        }
    }

    internal void DescribeProxy()
    {
        Proxy.Describe(_owner.Sender.ProxyFor(ToModel(), _owner.FindCollection(CollectionId)));
    }

    internal void SyncLocation()
    {
        CollectionName = _owner.FindCollection(CollectionId)?.Name ?? "Not saved to a collection";
        Location = _owner.LocationOf(CollectionId, SavedRequestId);
    }

    internal void SyncSendKind()
    {
        IsWebSocket = Stream.IsHub
            || WebSocketSession.IsWebSocketAddress(UrlText)
            || WebSocketSession.IsWebSocketAddress(UrlPreview);
        SendToolTip = Stream.IsHub
            ? "Connect to the SignalR hub (Ctrl+Enter)"
            : IsWebSocket
                ? "Connect to the WebSocket (Ctrl+Enter)"
                : "Send (Ctrl+Enter)";
    }

    internal void SyncUrlFromQuery()
    {
        if (_synchronizing)
        {
            return;
        }

        _synchronizing = true;
        try
        {
            UrlText = RequestUrl.Compose(_address, Query.ToModels());
        }
        finally
        {
            _synchronizing = false;
        }

        Edited();
    }

    internal void ApplyBodyModeChange(RequestBodyModeChangedMessage message)
    {
        SendCommand.NotifyCanExecuteChanged();
        if (message.SuggestedMethod is { } suggested)
        {
            Method = suggested;
        }

        if (!_loading && message.Mode == BodyMode.Grpc)
        {
            Section = BodySection;
        }
    }

    internal void NotifySendCanExecuteChanged()
    {
        SendCommand.NotifyCanExecuteChanged();
    }

    internal void Edited()
    {
        if (_loading)
        {
            return;
        }

        IsDirty = true;
        _owner.TabEdited(this);
    }

    private void Load(ApiRequest request, string? collectionId, string? savedRequestId)
    {
        _loading = true;
        try
        {
            _address = RequestTabMapper.ApplyRequest(this, request, collectionId, savedRequestId);
            _synchronizing = true;
            try
            {
                UrlText = RequestUrl.Compose(_address, request.Query);
            }
            finally
            {
                _synchronizing = false;
            }
        }
        finally
        {
            _loading = false;
        }

        SyncLocation();
        DescribeProxy();
        PreviewVariables();
        SendCommand.NotifyCanExecuteChanged();
    }

    partial void OnCollectionIdChanged(string? value)
    {
        SyncLocation();
    }

    partial void OnSavedRequestIdChanged(string? value)
    {
        SyncLocation();
    }

    partial void OnNameChanged(string value)
    {
        Edited();
    }

    partial void OnMethodChanged(string value)
    {
        Edited();
    }

    partial void OnUrlTextChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        AddressTyped();
        PreviewVariables();
        _messenger.Send(new RequestTabUrlChangedMessage(this));
    }

    // The resolved address also changes without typing: a collection's variables are saved, or the environment is pointed
    // at the mock server. The GraphQL editor looks its schema up again either way.
    partial void OnUrlPreviewChanged(string value)
    {
        _messenger.Send(new RequestTabUrlChangedMessage(this));
    }

    partial void OnResponseChanged(ApiResponseViewModel? value)
    {
        if (value?.Response is { } response
            && !Stream.IsHub
            && SignalRNegotiation.LooksLikeHub(response.StatusCode, response.Text))
        {
            Stream.OfferHub();
            ResponseSection = StreamSection;
        }
    }

    partial void OnResponseSectionChanged(string value)
    {
        if (value == HistorySection)
        {
            History.EnsureLoadedAsync().Forget(fault => _owner.Report("Response history could not be read: " + fault.Message));
        }
    }

    private void AddressTyped()
    {
        if (_synchronizing)
        {
            return;
        }

        _synchronizing = true;
        try
        {
            var (address, query, pathParameters) = RequestTabMapper.SyncAddress(
                UrlText,
                Query.ToModels(),
                PathParameters.ToModels());
            _address = address;
            Query.Load(query);
            PathParameters.Load(pathParameters);
        }
        finally
        {
            _synchronizing = false;
        }

        Edited();
    }

    private bool CanSend() => !BodyEditor.HasGrpcBody || BodyEditor.Grpc.CanCall;

    [RelayCommand]
    private void ShowSection(string? section)
    {
        if (!string.IsNullOrEmpty(section))
        {
            Section = section;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSend))]
    private Task SendAsync(CancellationToken cancellationToken) => _owner.SendAsync(this, cancellationToken);

    [RelayCommand]
    private Task SaveAsync() => _owner.SaveTabAsync(this, saveAs: false);

    [RelayCommand]
    private Task SaveAsAsync() => _owner.SaveTabAsync(this, saveAs: true);

    [RelayCommand]
    private void CopyCurl()
    {
        _owner.CopyCurl(this);
    }

    [RelayCommand]
    private void CopyAs()
    {
        if (BodyEditor.HasGrpcBody)
        {
            _owner.CopyGrpcurl(this, Settings.CopyWithCredentials);
        }
        else
        {
            _owner.CopyAs(this, Settings.CopyTarget, Settings.CopyWithCredentials);
        }
    }

    [RelayCommand]
    private void CopyJsonPath(JsonTreeNode? node)
    {
        if (node is { IsMore: false })
        {
            _owner.CopyText(node.Path, "Copied the path " + node.Path);
        }
    }

    [RelayCommand]
    private void CopyJsonValue(JsonTreeNode? node)
    {
        if (node is not { IsMore: false } || Response?.Response is not { } response)
        {
            return;
        }

        _owner.CopyText(JsonTree.ValueAt(response.Text, node.Path) ?? "", "Copied the value at " + node.Path);
    }

    [RelayCommand]
    private void AddTestForJson(JsonTreeNode? node)
    {
        if (node is not { IsMore: false })
        {
            return;
        }

        var test = RequestTabMapper.BuildTestForJson(node);
        Checks.Add(test);
        Section = TestsSection;
        _owner.Report($"Added the test: {ResponseTestRules.Describe(test)}. Send again to run it.");
    }

    [RelayCommand]
    private async Task CaptureJsonAsync(JsonTreeNode? node)
    {
        if (node is not { IsMore: false })
        {
            return;
        }

        var suggested = RequestTabMapper.SuggestCaptureVariable(node);
        var name = await _owner.PromptAsync(
            "Capture into a variable",
            $"Each time this request is sent, the value at {node.Path} is stored in the variable:",
            suggested);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        Checks.Add(new ResponseCapture
        {
            Variable = name.Trim(),
            Source = CaptureSource.JsonValue,
            Expression = node.Path,
            Secret = PostmanScripts.LooksSecret(name),
        });
        Section = TestsSection;
        _owner.Report($"Added a capture into {{{{{name.Trim()}}}}}. It is stored when the request is next sent.");
    }

    [RelayCommand]
    private void GenerateModels()
    {
        _owner.OpenCodeGenerator(this);
    }

    [RelayCommand]
    private void ShowHistory()
    {
        ResponseSection = HistorySection;
    }

    [RelayCommand]
    private void GoToCode()
    {
        if (Code is { } code)
        {
            _owner.OpenCode(code.FilePath, code.Line, code.Column);
        }
    }
}
