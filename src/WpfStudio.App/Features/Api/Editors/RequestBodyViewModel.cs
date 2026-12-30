using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The body of a request: its kind, and the text, form, file, GraphQL query or gRPC message sent. Every edit is sent as a
/// <see cref="RequestEditedMessage"/>, after a <see cref="BodyModeChangedMessage"/> when another kind is chosen; loading a
/// request sends neither.
/// </summary>
[NotifyPropertyChangedRecipients]
public sealed partial class RequestBodyViewModel : ObservableRecipient
{
    private readonly IApiEditorHost _host;
    private readonly Lazy<GraphQLEditorViewModel> _graphQL;
    private bool _isLoading;

    /// <summary>
    /// Makes an empty body. <paramref name="createGraphQL"/> makes the GraphQL editor, which works on the whole request,
    /// and <paramref name="loadGrpcDescriptors"/> reads what the gRPC section names with the request's address and sign-in.
    /// </summary>
    internal RequestBodyViewModel(
        IMessenger messenger,
        IApiEditorHost host,
        Func<GraphQLEditorViewModel> createGraphQL,
        GrpcDescriptorLoader loadGrpcDescriptors)
        : base(messenger)
    {
        _host = host;
        _graphQL = new Lazy<GraphQLEditorViewModel>(createGraphQL);
        Form = new KeyValueTableViewModel(messenger, new KeyValueTableOptions
        {
            KeyPlaceholder = "Field",
            PickFile = () => host.PickFileAsync("Choose a file to upload"),
        });
        Grpc = new GrpcRequestViewModel(messenger, host, this, loadGrpcDescriptors);
    }

    /// <summary>
    /// The kinds of body to choose from.
    /// </summary>
    public IReadOnlyList<Choice<BodyMode>> Modes { get; } =
    [
        new(BodyMode.None, "None"),
        new(BodyMode.Json, "JSON"),
        new(BodyMode.Text, "Text"),
        new(BodyMode.Xml, "XML"),
        new(BodyMode.FormUrlEncoded, "Form (URL-encoded)"),
        new(BodyMode.Multipart, "Form data (multipart)"),
        new(BodyMode.File, "File"),
        new(BodyMode.GraphQL, "GraphQL"),
        new(BodyMode.Grpc, "gRPC"),
    ];

    /// <summary>
    /// The fields and files of a form.
    /// </summary>
    public KeyValueTableViewModel Form { get; }

    /// <summary>
    /// The descriptors, service, method and deadline of a gRPC request. The message is <see cref="Text"/>; the metadata
    /// is the request's headers.
    /// </summary>
    public GrpcRequestViewModel Grpc { get; }

    /// <summary>
    /// The GraphQL body's schema, completion, checks and explorer. Made when the body editor first asks for it, and idle
    /// until it is shown.
    /// </summary>
    public GraphQLEditorViewModel GraphQL => _graphQL.Value;

    /// <summary>
    /// The chosen kind, which decides which of the other parts are sent.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsText))]
    [NotifyPropertyChangedFor(nameof(IsForm))]
    [NotifyPropertyChangedFor(nameof(IsFile))]
    [NotifyPropertyChangedFor(nameof(IsGraphQL))]
    [NotifyPropertyChangedFor(nameof(IsGrpc))]
    [NotifyPropertyChangedFor(nameof(Language))]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial BodyMode Mode { get; set; }

    /// <summary>
    /// The JSON, text or XML sent, the GraphQL query, or the gRPC message as JSON.
    /// </summary>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>
    /// The file sent as the whole body.
    /// </summary>
    [ObservableProperty]
    public partial string FilePath { get; set; } = "";

    /// <summary>
    /// The variables of a GraphQL body, as JSON; the query is <see cref="Text"/>.
    /// </summary>
    [ObservableProperty]
    public partial string GraphQLVariables { get; set; } = "";

    /// <summary>
    /// Which operation of a GraphQL document with several is sent; null for none.
    /// </summary>
    [ObservableProperty]
    public partial string? GraphQLOperation { get; set; }

    /// <summary>
    /// The body is typed as plain text, JSON or XML.
    /// </summary>
    public bool IsText => Mode is BodyMode.Json or BodyMode.Text or BodyMode.Xml;

    /// <summary>
    /// The body is a table of fields.
    /// </summary>
    public bool IsForm => Mode is BodyMode.FormUrlEncoded or BodyMode.Multipart;

    /// <summary>
    /// The body is a file's contents.
    /// </summary>
    public bool IsFile => Mode == BodyMode.File;

    /// <summary>
    /// The body is a GraphQL query with its variables.
    /// </summary>
    public bool IsGraphQL => Mode == BodyMode.GraphQL;

    /// <summary>
    /// The request is a gRPC call.
    /// </summary>
    public bool IsGrpc => Mode == BodyMode.Grpc;

    /// <summary>
    /// The language the text editor colours <see cref="Text"/> as.
    /// </summary>
    public string Language => Mode switch
    {
        BodyMode.Json => "json",
        BodyMode.Xml  => "xml",
        _             => "text",
    };

    /// <summary>
    /// The dot beside the Body section's title when the request has a body.
    /// </summary>
    public string Label => Mode == BodyMode.None ? "" : "•";

    [RelayCommand]
    private async Task BrowseFileAsync()
    {
        if (await _host.PickFileAsync("Choose the file to send") is { } path)
        {
            FilePath = path;
        }
    }

    [RelayCommand]
    private void Format()
    {
        if (Mode == BodyMode.GraphQL)
        {
            GraphQLVariables = Indent(GraphQLVariables, "The variables are not valid JSON: ");
        }
        else if (Mode is BodyMode.Json or BodyMode.Grpc)
        {
            Text = Indent(Text, "The body is not valid JSON: ");
        }
    }

    /// <summary>
    /// Shows a request's saved body.
    /// </summary>
    public void Load(ApiRequest request)
    {
        _isLoading = true;
        try
        {
            Text = request.Body;
            Mode = request.BodyMode;
            FilePath = request.BodyFilePath;
            GraphQLVariables = request.GraphQLVariables;
            GraphQLOperation = request.GraphQLOperation;
            Form.Load(request.Form);
            Grpc.Load(request.Grpc);
        }
        finally
        {
            _isLoading = false;
        }
    }

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        if (!_isLoading)
        {
            Messenger.Send<RequestEditedMessage>();
        }
    }

    partial void OnModeChanged(BodyMode value)
    {
        if (_isLoading)
        {
            return;
        }

        // The method first: server reflection reads the request as it now is.
        Messenger.Send(new BodyModeChangedMessage(value));
        if (value == BodyMode.Grpc)
        {
            Grpc.EnsureLoaded();
        }
    }

    partial void OnTextChanged(string value) => Messenger.Send<BodyTextChangedMessage>();

    partial void OnGraphQLOperationChanged(string? value) => Messenger.Send<GraphQLOperationChangedMessage>();

    private string Indent(string json, string problem)
    {
        var result = JsonIndenter.Indent(json);
        if (result.Problem is not null)
        {
            _host.Report(problem + result.Problem);
        }

        return result.Text;
    }
}
