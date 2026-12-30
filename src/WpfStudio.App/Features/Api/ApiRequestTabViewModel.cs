using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Api.Testing;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One open request: the editors of its parts (address, headers, body, sign-in, tests, proxy and settings), its latest
/// response, its history and live stream, and the code it was found in.
/// </summary>
/// <remarks>
/// The editors send what is edited on a messenger that only this tab and they use. The tab listens to it until it is closed.
/// </remarks>
public sealed partial class ApiRequestTabViewModel :
    ObservableRecipient,
    IRecipient<RequestEditedMessage>,
    IRecipient<AddressEditedMessage>,
    IRecipient<KeyValueTableEditedMessage>,
    IRecipient<ProxyEditedMessage>,
    IRecipient<BodyModeChangedMessage>,
    IRecipient<GrpcMethodSelectedMessage>,
    IRecipient<ShowRequestSectionMessage>
{
    /// <summary>
    /// The method shown in the method box and the sidebar for a gRPC request.
    /// </summary>
    public const string GrpcMethodLabel = "GRPC";

    private readonly ApiClientViewModel _owner;

    /// <summary>
    /// Shows a request. The <paramref name="messenger"/> is this tab's own: on one shared with another tab, an edit in
    /// either would mark both.
    /// </summary>
    internal ApiRequestTabViewModel(IMessenger messenger, ApiClientViewModel owner, OpenedRequest opened)
        : base(messenger)
    {
        _owner = owner;
        Address = new RequestAddressViewModel(messenger);
        Headers = new KeyValueTableViewModel(messenger, new KeyValueTableOptions { KeyPlaceholder = "Header" });
        Body = new RequestBodyViewModel(
            messenger,
            owner,
            () => new GraphQLEditorViewModel(messenger, this, owner),
            (call, cancellationToken) => owner.LoadGrpcDescriptorsAsync(this, cancellationToken, call));
        Auth = new AuthEditorViewModel(
            messenger,
            EditorTarget.Request,
            (settings, cancellationToken) => owner.RequestTokenAsync(this, settings, cancellationToken));
        Checks = new ChecksEditorViewModel(messenger);
        Proxy = new ProxyEditorViewModel(messenger, EditorTarget.Request);
        Settings = new RequestSettingsViewModel(messenger);
        CopyAs = new CopyAsViewModel(owner, this);
        ResponseTree = new ResponseTreeViewModel(messenger, owner, Checks);
        History = new ApiHistoryViewModel(owner, this);
        Stream = new ApiStreamViewModel(owner, this);

        Load(opened);

        // Listening starts once everything is loaded, so that loading does not count as an edit.
        IsActive = true;
    }

    /// <summary>
    /// Tells this tab apart from another one that shows the same request.
    /// </summary>
    public string TabId { get; } = ApiRequest.NewId();

    /// <summary>
    /// The address bar and the query and path parameters.
    /// </summary>
    public RequestAddressViewModel Address { get; }

    /// <summary>
    /// The headers sent, or the metadata of a gRPC call.
    /// </summary>
    public KeyValueTableViewModel Headers { get; }

    /// <summary>
    /// The body sent, of whichever kind.
    /// </summary>
    public RequestBodyViewModel Body { get; }

    /// <summary>
    /// How the request signs in.
    /// </summary>
    public AuthEditorViewModel Auth { get; }

    /// <summary>
    /// The tests run on the response, and the values captured from it.
    /// </summary>
    public ChecksEditorViewModel Checks { get; }

    /// <summary>
    /// The proxy the request goes through.
    /// </summary>
    public ProxyEditorViewModel Proxy { get; }

    /// <summary>
    /// The timeout, redirects, certificates and cookies, and the notes.
    /// </summary>
    public RequestSettingsViewModel Settings { get; }

    /// <summary>
    /// Copies the request for use elsewhere.
    /// </summary>
    public CopyAsViewModel CopyAs { get; }

    /// <summary>
    /// What can be done with a value in the response's JSON tree.
    /// </summary>
    public ResponseTreeViewModel ResponseTree { get; }

    /// <summary>
    /// The responses kept from earlier sends.
    /// </summary>
    public ApiHistoryViewModel History { get; }

    /// <summary>
    /// The live WebSocket, SignalR or event stream connection.
    /// </summary>
    public ApiStreamViewModel Stream { get; }

    /// <summary>
    /// The methods offered. Another one can be typed.
    /// </summary>
    public IReadOnlyList<string> Methods => ApiRequestBuilder.Methods;

    /// <summary>
    /// The name the request is saved under.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string Name { get; set; } = "";

    /// <summary>
    /// The HTTP method as typed, or <see cref="GrpcMethodLabel"/>.
    /// </summary>
    [ObservableProperty]
    public partial string Method { get; set; } = "GET";

    /// <summary>
    /// There are changes that are not saved.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial bool IsDirty { get; set; }

    /// <summary>
    /// The part of the request that is shown: one of <see cref="ApiSections"/>.
    /// </summary>
    [ObservableProperty]
    public partial string Section { get; set; } = ApiSections.Params;

    /// <summary>
    /// The part of the response that is shown.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResponseShown))]
    public partial string ResponseSection { get; set; } = ApiSections.Body;

    /// <summary>
    /// What came back from the last send: a response, or why there was none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResponse))]
    [NotifyPropertyChangedFor(nameof(IsResponseShown))]
    public partial ApiResponseViewModel? Response { get; set; }

    /// <summary>
    /// The collection whose variables, sign-in and proxy the request uses. Null for none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollectionName))]
    [NotifyPropertyChangedFor(nameof(Location))]
    public partial string? CollectionId { get; set; }

    /// <summary>
    /// The saved request that this tab edits. Null for one that is not saved yet.
    /// </summary>
    [ObservableProperty]
    public partial string? SavedRequestId { get; set; }

    /// <summary>
    /// The OpenAPI schema of the body, which C# models can be generated from.
    /// </summary>
    public string? RequestSchema { get; private set; }

    /// <summary>
    /// The OpenAPI schema of the response, which C# models can be generated from.
    /// </summary>
    public string? ResponseSchema { get; private set; }

    /// <summary>
    /// The code this request was made from by Find in solution, or null.
    /// </summary>
    public CodeLink? Code { get; private set; }

    /// <summary>
    /// There is code to go to.
    /// </summary>
    public bool HasCode => Code is not null;

    /// <summary>
    /// What "Go to code" opens.
    /// </summary>
    public string CodeToolTip => Code is null
        ? ""
        : $"Go to the {Code.Kind.ToLowerInvariant()} this request was made from: {Path.GetFileName(Code.FilePath)}, line {Code.Line}";

    /// <summary>
    /// The name on the tab, with a dot while there are unsaved changes.
    /// </summary>
    public string Title => (Name.Length > 0 ? Name : "Untitled request") + (IsDirty ? " •" : "");

    /// <summary>
    /// The request was sent, and something came back.
    /// </summary>
    public bool HasResponse => Response is not null;

    /// <summary>
    /// The response area is shown: for a response, or for the History or Stream section chosen before any arrived.
    /// </summary>
    public bool IsResponseShown => HasResponse || ResponseSection is ApiSections.History or ApiSections.Stream;

    /// <summary>
    /// The name of the request's collection.
    /// </summary>
    public string CollectionName => _owner.FindCollection(CollectionId)?.Name ?? "Not saved to a collection";

    /// <summary>
    /// The folders the request is saved in.
    /// </summary>
    public string Location => _owner.LocationOf(CollectionId, SavedRequestId);

    /// <summary>
    /// The address is a WebSocket's or a SignalR hub's, so Send connects instead.
    /// </summary>
    public bool IsWebSocket => Stream.IsHub || Address.IsWebSocket;

    /// <summary>
    /// What the Send button does with this address.
    /// </summary>
    public string SendLabel => IsWebSocket ? "Connect" : "Send";

    /// <summary>
    /// What the Send button does, with its shortcut.
    /// </summary>
    public string SendToolTip => this switch
    {
        { Stream.IsHub: true } => "Connect to the SignalR hub (Ctrl+Enter)",
        { IsWebSocket: true }  => "Connect to the WebSocket (Ctrl+Enter)",
        _                      => "Send (Ctrl+Enter)",
    };

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSend))]
    private Task SendAsync(CancellationToken cancellationToken) => _owner.SendAsync(this, cancellationToken);

    [RelayCommand]
    private Task SaveAsync() => _owner.SaveTabAsync(this, saveAs: false);

    [RelayCommand]
    private Task SaveAsAsync() => _owner.SaveTabAsync(this, saveAs: true);

    [RelayCommand]
    private void GenerateModels() => _owner.OpenCodeGenerator(this);

    [RelayCommand]
    private void GoToCode()
    {
        if (Code is not null)
        {
            _owner.OpenCode(Code.FilePath, Code.Line, Code.Column);
        }
    }

    [RelayCommand]
    private void ShowSection(string? section)
    {
        if (!string.IsNullOrEmpty(section))
        {
            Section = section;
        }
    }

    [RelayCommand]
    private void ShowHistory() => ResponseSection = ApiSections.History;

    /// <summary>
    /// The request as it is saved and sent.
    /// </summary>
    public ApiRequest ToModel() => new()
    {
        Id = SavedRequestId ?? ApiRequest.NewId(),
        Name = Name.Trim().Length > 0 ? Name.Trim() : "Untitled request",
        Method = Method.Trim().ToUpperInvariant(),
        Url = Address.Url,
        Query = Address.Query.ToModels(),
        PathParameters = Address.PathParameters.ToModels(),
        Headers = Headers.ToModels(),
        BodyMode = Body.Mode,
        Body = Body.Text,
        Form = Body.Form.ToModels(),
        BodyFilePath = Body.FilePath,
        GraphQLVariables = Body.GraphQLVariables,
        GraphQLOperation = Body.GraphQLOperation,
        Auth = Auth.ToModel(),
        Proxy = Proxy.ToModel(),
        Settings = Settings.ToModel(),
        Description = Settings.Description,
        RequestSchema = RequestSchema,
        ResponseSchema = ResponseSchema,
        Tests = Checks.ToTests(),
        Captures = Checks.ToCaptures(),
        Messages = Stream.MessagesModel(),
        Code = Code,
        Grpc = Body.Grpc.ToModel(),
    };

    /// <summary>
    /// A part of the request was edited.
    /// </summary>
    public void Receive(RequestEditedMessage message) => MarkEdited();

    /// <summary>
    /// A parameter, header or form field was edited.
    /// </summary>
    public void Receive(KeyValueTableEditedMessage message) => MarkEdited();

    /// <summary>
    /// The address was edited, so what it resolves to is shown again.
    /// </summary>
    public void Receive(AddressEditedMessage message)
    {
        MarkEdited();
        PreviewVariables();
    }

    /// <summary>
    /// The proxy was edited, so where the request goes is worked out again.
    /// </summary>
    public void Receive(ProxyEditedMessage message)
    {
        MarkEdited();
        DescribeProxy();
    }

    /// <summary>
    /// Choosing gRPC shows GRPC as the method; leaving it for another body goes back to POST. Choosing GraphQL on a request
    /// that is still a GET makes it a POST: a new request starts as a GET, which would put the whole query in the address,
    /// and servers refuse mutations (and often every query) sent that way. GET can be chosen again afterwards for a server
    /// that wants it; a saved request is loaded as it was saved.
    /// </summary>
    public void Receive(BodyModeChangedMessage message)
    {
        SendCommand.NotifyCanExecuteChanged();
        if (message.Mode == BodyMode.Grpc)
        {
            Method = GrpcMethodLabel;
            Section = ApiSections.Body;
        }
        else if (IsMethod(GrpcMethodLabel))
        {
            Method = "POST";
        }
        else if (message.Mode == BodyMode.GraphQL && IsMethod("GET"))
        {
            Method = "POST";
            _owner.Report("GraphQL is sent as a POST. Choose GET to send the query in the address instead.");
        }
    }

    /// <summary>
    /// Another gRPC method was selected, which may be one that cannot be sent.
    /// </summary>
    public void Receive(GrpcMethodSelectedMessage message) => SendCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// A part of the request asks for one of its sections to be shown.
    /// </summary>
    public void Receive(ShowRequestSectionMessage message) => Section = message.Section;

    /// <summary>
    /// After saving: this tab now edits that saved request.
    /// </summary>
    internal void MarkSaved(string collectionId, string requestId)
    {
        CollectionId = collectionId;
        SavedRequestId = requestId;
        IsDirty = false;
        OnPropertyChanged(nameof(Location));
        History.Reset();
    }

    /// <summary>
    /// Shows again what comes from the collection, after it was renamed, moved or given other settings.
    /// </summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(CollectionName));
        OnPropertyChanged(nameof(Location));
        DescribeProxy();
        PreviewVariables();
        Auth.RefreshStatus();
    }

    /// <summary>
    /// Shows what the address resolves to with the active environment, so a wrong one is noticed before sending.
    /// </summary>
    internal void PreviewVariables()
    {
        Address.ShowPreview(VariablePreview.For(Address.Text, _owner.FindCollection(CollectionId), _owner.CurrentEnvironment));
        OnSendKindChanged();
    }

    /// <summary>
    /// Shows a response and how its tests and captures went.
    /// </summary>
    internal void ShowResponse(ApiResponseViewModel response, ChecksOutcome checks)
    {
        response.Checks = checks;
        Checks.ShowResults(checks);
        Response = response;
        if (checks.Tests.Count > 0 && checks.Failed > 0)
        {
            ResponseSection = ApiSections.Tests;
        }
    }

    internal void DescribeProxy() => Proxy.Describe(_owner.Sender.ProxyFor(ToModel(), _owner.FindCollection(CollectionId)));

    /// <summary>
    /// A saved WebSocket message was added or removed, or the hub's settings changed: the request has unsaved changes.
    /// </summary>
    internal void MessagesEdited() => MarkEdited();

    /// <summary>
    /// The request became a SignalR hub or stopped being one: Send connects or sends.
    /// </summary>
    internal void StreamKindChanged() => OnSendKindChanged();

    partial void OnNameChanged(string value) => MarkEdited();

    partial void OnMethodChanged(string value) => MarkEdited();

    partial void OnResponseChanged(ApiResponseViewModel? value)
    {
        ResponseTree.Response = value?.Response;

        // A plain send answered as a hub answers: the Stream section offers to connect to it as one.
        if (value?.Response is { } response && !Stream.IsHub && SignalRNegotiation.LooksLikeHub(response.StatusCode, response.Text))
        {
            Stream.OfferHub();
            ResponseSection = ApiSections.Stream;
        }
    }

    partial void OnResponseSectionChanged(string value)
    {
        if (value == ApiSections.History)
        {
            History.EnsureLoadedAsync().Forget(fault => _owner.Report("Response history could not be read: " + fault.Message));
        }
    }

    private void Load(OpenedRequest opened)
    {
        var request = opened.Request;

        CollectionId = opened.CollectionId;
        SavedRequestId = opened.SavedRequestId;
        Name = request.Name;
        Method = request.Method;
        Address.Load(request);
        Headers.Load(request.Headers);
        Body.Load(request);
        Auth.Load(request.Auth);
        Checks.Load(request.Tests, request.Captures);
        Proxy.Load(request.Proxy);
        Settings.Load(request.Settings, request.Description);
        Stream.LoadMessages(request.Messages);
        RequestSchema = request.RequestSchema;
        ResponseSchema = request.ResponseSchema;
        Code = request.Code;
        Section = request.BodyMode != BodyMode.None && request.Query.Count == 0 ? ApiSections.Body : ApiSections.Params;
        IsDirty = opened.IsDirty;

        DescribeProxy();
        PreviewVariables();
    }

    private void MarkEdited()
    {
        if (IsActive)
        {
            IsDirty = true;
            _owner.TabEdited(this);
        }
    }

    private bool IsMethod(string method) => Method.Trim().Equals(method, StringComparison.OrdinalIgnoreCase);

    // Send is off for a gRPC method this client cannot call, such as a client stream; the gRPC section says why.
    private bool CanSend() => !Body.IsGrpc || Body.Grpc.CanCall;

    private void OnSendKindChanged()
    {
        OnPropertyChanged(nameof(IsWebSocket));
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(SendToolTip));
    }
}
