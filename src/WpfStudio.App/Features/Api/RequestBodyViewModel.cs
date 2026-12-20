using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>The body section of an open request tab: mode, raw text, file path, multipart/form table, GraphQL, and gRPC state.</summary>
public sealed partial class RequestBodyViewModel : ObservableObject, IDisposable
{
    private static readonly JsonDocumentOptions LenientJsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly ApiClientViewModel _owner;
    private readonly ApiRequestTabViewModel _tab;
    private readonly IMessenger _messenger;

    // Kept as a field so Dispose can deactivate without lazily constructing the editor.
    private GraphQLEditorViewModel? _graphQL;
    private bool _loading;

    internal RequestBodyViewModel(
        ApiClientViewModel owner,
        ApiRequestTabViewModel tab,
        IMessenger messenger)
    {
        _owner = owner;
        _tab = tab;
        _messenger = messenger;
        Form = new KeyValueTableViewModel(
            "Field",
            "Value",
            allowFiles: true,
            pickFile: () => owner.PickFileAsync("Choose a file to upload"),
            messenger: messenger,
            role: KeyValueTableRole.Form);
        Grpc = new GrpcRequestViewModel(owner, tab);
    }

    public KeyValueTableViewModel Form { get; }

    public GrpcRequestViewModel Grpc { get; }

    /// <summary>The GraphQL body's schema, completion, checks, and explorer; created on first access.</summary>
    public GraphQLEditorViewModel GraphQL => _graphQL ??= new GraphQLEditorViewModel(_tab, _owner);

    public IReadOnlyList<Choice<BodyMode>> BodyModes { get; } =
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTextBody))]
    [NotifyPropertyChangedFor(nameof(HasFormBody))]
    [NotifyPropertyChangedFor(nameof(HasFileBody))]
    [NotifyPropertyChangedFor(nameof(HasGraphQLBody))]
    [NotifyPropertyChangedFor(nameof(HasGrpcBody))]
    [NotifyPropertyChangedFor(nameof(BodyLanguage))]
    [NotifyPropertyChangedFor(nameof(BodyLabel))]
    public partial BodyMode BodyMode { get; set; }

    [ObservableProperty]
    public partial string Body { get; set; } = "";

    [ObservableProperty]
    public partial string BodyFilePath { get; set; } = "";

    /// <summary>The variables of a GraphQL body, as JSON; the query is <see cref="Body"/>.</summary>
    [ObservableProperty]
    public partial string GraphQLVariables { get; set; } = "";

    /// <summary>Which operation of a GraphQL document with several is sent; null for none.</summary>
    [ObservableProperty]
    public partial string? GraphQLOperation { get; set; }

    public bool HasTextBody => BodyMode is BodyMode.Json or BodyMode.Text or BodyMode.Xml;

    public bool HasGraphQLBody => BodyMode == BodyMode.GraphQL;

    public bool HasFormBody => BodyMode is BodyMode.FormUrlEncoded or BodyMode.Multipart;

    public bool HasFileBody => BodyMode == BodyMode.File;

    public bool HasGrpcBody => BodyMode == BodyMode.Grpc;

    public string BodyLanguage => BodyMode switch
    {
        BodyMode.Json => "json",
        BodyMode.Xml => "xml",
        _ => "text",
    };

    public string BodyLabel => BodyMode == BodyMode.None ? "" : "•";

    internal void Load(ApiRequest request)
    {
        _loading = true;
        try
        {
            Body = request.Body;
            BodyMode = request.BodyMode;
            BodyFilePath = request.BodyFilePath;
            GraphQLVariables = request.GraphQLVariables;
            GraphQLOperation = request.GraphQLOperation;
            Form.Load(request.Form);
            Grpc.Load(request.Grpc);
        }
        finally
        {
            _loading = false;
        }
    }

    public void Dispose()
    {
        _graphQL?.Deactivate();
    }

    partial void OnBodyChanged(string value)
    {
        NotifyEdited();
    }

    partial void OnBodyFilePathChanged(string value)
    {
        NotifyEdited();
    }

    partial void OnGraphQLVariablesChanged(string value)
    {
        NotifyEdited();
    }

    partial void OnGraphQLOperationChanged(string? value)
    {
        NotifyEdited();
    }

    partial void OnBodyModeChanged(BodyMode value)
    {
        if (_loading)
        {
            _messenger.Send(new RequestBodyModeChangedMessage(this, value, null));
            return;
        }

        string? suggestedMethod = null;
        if (value == BodyMode.Grpc)
        {
            suggestedMethod = ApiRequestTabViewModel.GrpcMethodLabel;
            Grpc.EnsureLoaded();
        }
        else if (value == BodyMode.GraphQL
            && _tab.Method.Trim().Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            suggestedMethod = "POST";
            _owner.Report("GraphQL is sent as a POST. Choose GET to send the query in the address instead.");
        }
        else if (_tab.Method.Trim().Equals(ApiRequestTabViewModel.GrpcMethodLabel, StringComparison.OrdinalIgnoreCase))
        {
            suggestedMethod = "POST";
        }

        _messenger.Send(new RequestBodyModeChangedMessage(this, value, suggestedMethod));
        NotifyEdited();
    }

    private void NotifyEdited()
    {
        if (_loading)
        {
            return;
        }

        _messenger.Send(new RequestBodyEditedMessage(this));
    }

    [RelayCommand]
    private async Task BrowseBodyFileAsync()
    {
        if (await _owner.PickFileAsync("Choose the file to send") is { } path)
        {
            BodyFilePath = path;
        }
    }

    /// <summary>Indents a JSON body (or GraphQL variables) so a pasted one-liner can be read and edited.</summary>
    [RelayCommand]
    private void FormatBody()
    {
        if (BodyMode == BodyMode.GraphQL)
        {
            GraphQLVariables = TryFormatJson(GraphQLVariables, "The variables are not valid JSON: ");
            return;
        }

        if (BodyMode is not (BodyMode.Json or BodyMode.Grpc))
        {
            return;
        }

        Body = TryFormatJson(Body, "The body is not valid JSON: ");
    }

    private string TryFormatJson(string text, string errorPrefix)
    {
        if (text.Trim().Length == 0)
        {
            return text;
        }

        try
        {
            using var document = JsonDocument.Parse(text, LenientJsonOptions);
            return JsonSerializer.Serialize(document.RootElement, ApiJson.Readable);
        }
        catch (JsonException exception)
        {
            _owner.Report(errorPrefix + exception.Message);
            return text;
        }
    }
}
