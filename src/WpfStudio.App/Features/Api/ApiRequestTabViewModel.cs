using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Export;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One open request: the address bar, its tables, body, sign-in, tests, proxy and settings, and its latest response. The
/// address bar and the Params table are two views of the same query: editing either updates the other.
/// </summary>
public sealed partial class ApiRequestTabViewModel : ObservableObject
{
    public const string ParamsSection = "Params", HeadersSection = "Headers", BodySection = "Body", AuthSection = "Auth", ProxySection = "Proxy", SettingsSection = "Settings", DocsSection = "Docs", TestsSection = "Tests";
    private readonly ApiClientViewModel _owner;
    private string _address = "";
    private bool _synchronizing;
    private bool _loading;

    internal ApiRequestTabViewModel(ApiClientViewModel owner, ApiRequest request, string? collectionId, string? savedRequestId, bool isDirty)
    {
        _owner = owner;
        Query = new("Parameter", "Value");
        PathParameters = new("Name", "Value");
        Headers = new("Header", "Value");
        Form = new("Field", "Value", allowFiles: true, pickFile: () => owner.PickFileAsync("Choose a file to upload"));
        Auth = new(allowInherit: true, (settings, cancellationToken) => owner.RequestTokenAsync(this, settings, cancellationToken));
        Checks = new();
        Proxy = new(forRequest: true);
        History = new(owner, this);
        Stream = new(owner, this);
        Grpc = new(owner, this);
        Load(request, collectionId, savedRequestId);
        IsDirty = isDirty;
        Query.Changed += QueryChanged;
        PathParameters.Changed += Edited;
        Headers.Changed += Edited;
        Form.Changed += Edited;
        Auth.Changed += Edited;
        Checks.Changed += Edited;
        Proxy.Changed += () => { Edited(); DescribeProxy(); };
    }

    public string TabId { get; } = ApiRequest.NewId();
    public KeyValueTableViewModel Query { get; }
    public KeyValueTableViewModel PathParameters { get; }
    public KeyValueTableViewModel Headers { get; }
    public KeyValueTableViewModel Form { get; }
    public AuthEditorViewModel Auth { get; }
    public ChecksEditorViewModel Checks { get; }
    public ProxyEditorViewModel Proxy { get; }
    public IReadOnlyList<string> Methods => ApiRequestBuilder.Methods;
    public IReadOnlyList<Choice<BodyMode>> BodyModes { get; } =
    [
        new(BodyMode.None, "None"), new(BodyMode.Json, "JSON"), new(BodyMode.Text, "Text"), new(BodyMode.Xml, "XML"),
        new(BodyMode.FormUrlEncoded, "Form (URL-encoded)"), new(BodyMode.Multipart, "Form data (multipart)"), new(BodyMode.File, "File"),
        new(BodyMode.GraphQL, "GraphQL"), new(BodyMode.Grpc, "gRPC"),
    ];
    public IReadOnlyList<Choice<SnippetTarget>> SnippetTargets { get; } = RequestSnippets.Targets.Select(entry => new Choice<SnippetTarget>(entry.Target, entry.Label)).ToArray();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Method { get; set; } = "GET";
    [ObservableProperty] public partial string UrlText { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTextBody), nameof(HasFormBody), nameof(HasFileBody), nameof(HasGraphQLBody), nameof(HasGrpcBody), nameof(BodyLanguage), nameof(BodyLabel))] public partial BodyMode BodyMode { get; set; }
    [ObservableProperty] public partial string Body { get; set; } = "";
    [ObservableProperty] public partial string BodyFilePath { get; set; } = "";
    /// <summary>The variables of a GraphQL body, as JSON; the query is <see cref="Body"/>.</summary>
    [ObservableProperty] public partial string GraphQLVariables { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial int TimeoutSeconds { get; set; } = 100;
    [ObservableProperty] public partial bool FollowRedirects { get; set; } = true;
    [ObservableProperty] public partial bool VerifyCertificates { get; set; } = true;
    [ObservableProperty] public partial bool UseCookies { get; set; } = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] public partial bool IsDirty { get; set; }
    [ObservableProperty] public partial string Section { get; set; } = ParamsSection;
    /// <summary>Body, Headers, Cookies or Details: which part of the response is shown.</summary>
    [ObservableProperty] public partial string ResponseSection { get; set; } = "Body";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResponse))] public partial ApiResponseViewModel? Response { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CollectionName), nameof(Location))] public partial string? CollectionId { get; set; }
    [ObservableProperty] public partial string? SavedRequestId { get; set; }
    /// <summary>"Copy as": the language the request is copied in, and whether credentials are copied or left as placeholders.</summary>
    [ObservableProperty] public partial SnippetTarget CopyTarget { get; set; } = SnippetTarget.CurlBash;
    [ObservableProperty] public partial bool CopyWithCredentials { get; set; }
    /// <summary>The address with its variables filled in and secrets masked; empty when it has no variables.</summary>
    [ObservableProperty] public partial string UrlPreview { get; set; } = "";
    /// <summary>"Not defined: version, tenant" when the address uses variables nothing defines.</summary>
    [ObservableProperty] public partial string MissingVariables { get; set; } = "";

    public string? RequestSchema { get; private set; }
    public string? ResponseSchema { get; private set; }
    public string Title => (Name.Length > 0 ? Name : "Untitled request") + (IsDirty ? " •" : "");
    public bool HasResponse => Response is not null;
    public bool HasTextBody => BodyMode is BodyMode.Json or BodyMode.Text or BodyMode.Xml;
    public bool HasGraphQLBody => BodyMode == BodyMode.GraphQL;
    public bool HasFormBody => BodyMode is BodyMode.FormUrlEncoded or BodyMode.Multipart;
    public bool HasFileBody => BodyMode == BodyMode.File;
    public string BodyLanguage => BodyMode switch { BodyMode.Json => "json", BodyMode.Xml => "xml", _ => "text" };
    public string BodyLabel => BodyMode == BodyMode.None ? "" : "•";
    public string CollectionName => _owner.FindCollection(CollectionId)?.Name ?? "Not saved to a collection";
    public string Location => _owner.LocationOf(CollectionId, SavedRequestId);

    private void Load(ApiRequest request, string? collectionId, string? savedRequestId)
    {
        _loading = true;
        try
        {
            CollectionId = collectionId; SavedRequestId = savedRequestId;
            Name = request.Name; Method = request.Method; Body = request.Body; BodyMode = request.BodyMode; BodyFilePath = request.BodyFilePath; Description = request.Description;
            GraphQLVariables = request.GraphQLVariables;
            GraphQLOperation = request.GraphQLOperation;
            Checks.Load(request.Tests, request.Captures);
            TimeoutSeconds = request.Settings.TimeoutSeconds; FollowRedirects = request.Settings.FollowRedirects; VerifyCertificates = request.Settings.VerifyCertificates; UseCookies = request.Settings.UseCookies;
            RequestSchema = request.RequestSchema; ResponseSchema = request.ResponseSchema;
            _address = request.Url;
            Query.Load(request.Query); PathParameters.Load(request.PathParameters); Headers.Load(request.Headers); Form.Load(request.Form);
            Auth.Load(request.Auth); Proxy.Load(request.Proxy);
            LoadStreams(request);
            Grpc.Load(request.Grpc);
            _synchronizing = true;
            try { UrlText = RequestUrl.Compose(_address, request.Query); }
            finally { _synchronizing = false; }
            Section = request.BodyMode != BodyMode.None && request.Query.Count == 0 ? BodySection : ParamsSection;
        }
        finally { _loading = false; }
        DescribeProxy();
        PreviewVariables();
    }

    public ApiRequest ToModel() => new()
    {
        Id = SavedRequestId ?? ApiRequest.NewId(),
        Name = Name.Trim().Length > 0 ? Name.Trim() : "Untitled request",
        Method = Method.Trim().ToUpperInvariant(),
        Url = _address,
        Query = Query.ToModels(),
        PathParameters = PathParameters.ToModels(),
        Headers = Headers.ToModels(),
        BodyMode = BodyMode,
        Body = Body,
        Form = Form.ToModels(),
        BodyFilePath = BodyFilePath,
        GraphQLVariables = GraphQLVariables,
        GraphQLOperation = GraphQLOperation,
        Auth = Auth.ToModel(),
        Proxy = Proxy.ToModel(),
        Settings = new RequestSettings { TimeoutSeconds = Math.Max(0, TimeoutSeconds), FollowRedirects = FollowRedirects, VerifyCertificates = VerifyCertificates, UseCookies = UseCookies },
        Description = Description,
        RequestSchema = RequestSchema,
        ResponseSchema = ResponseSchema,
        Tests = Checks.ToTests(),
        Captures = Checks.ToCaptures(),
        Messages = Stream.MessagesModel(),
        Code = Code,
        Grpc = Grpc.ToModel(),
    };

    /// <summary>After saving: this tab now edits that saved request.</summary>
    internal void MarkSaved(string collectionId, string requestId)
    {
        CollectionId = collectionId;
        SavedRequestId = requestId;
        IsDirty = false;
        OnPropertyChanged(nameof(Location));
        History.Reset();
    }

    internal void Refresh() { OnPropertyChanged(nameof(CollectionName)); OnPropertyChanged(nameof(Location)); DescribeProxy(); PreviewVariables(); Auth.RefreshStatus(); }

    /// <summary>Shows what the address resolves to with the active environment, so a wrong one is noticed before sending.</summary>
    internal void PreviewVariables()
    {
        var preview = VariablePreview.For(UrlText, _owner.FindCollection(CollectionId), _owner.CurrentEnvironment);
        UrlPreview = preview?.Text ?? "";
        MissingVariables = preview is { Missing.Count: > 0 } ? "Not defined: " + string.Join(", ", preview.Missing) : "";
        AddressKindChanged();
    }

    /// <summary>Shows a response and how its tests and captures went.</summary>
    internal void ShowResponse(ApiResponseViewModel response, ChecksOutcome checks)
    {
        response.Checks = checks;
        Checks.ShowResults(checks);
        Response = response;
        if (checks.Tests.Count > 0 && checks.Failed > 0) ResponseSection = TestsSection;
    }

    internal void DescribeProxy() => Proxy.Describe(_owner.Sender.ProxyFor(ToModel(), _owner.FindCollection(CollectionId)));

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(UrlText): AddressTyped(); PreviewVariables(); break;
            case nameof(Name) or nameof(Method) or nameof(Body) or nameof(BodyMode) or nameof(BodyFilePath) or nameof(Description) or nameof(TimeoutSeconds) or nameof(FollowRedirects) or nameof(VerifyCertificates) or nameof(UseCookies)
                or nameof(GraphQLVariables):
                Edited();
                break;
        }
    }

    private void Edited()
    {
        if (_loading) return;
        IsDirty = true;
        _owner.TabEdited(this);
    }

    // The address bar was typed in: its query replaces the enabled rows, and disabled rows stay where they were.
    private void AddressTyped()
    {
        if (_synchronizing) return;
        _synchronizing = true;
        try
        {
            var (address, typed) = RequestUrl.Split(UrlText);
            _address = address;
            var disabled = Query.ToModels().Where(row => !row.Enabled).ToList();
            var existing = Query.ToModels();
            foreach (var row in typed) row.Description = existing.FirstOrDefault(old => old.Enabled && old.Key == row.Key)?.Description ?? "";
            Query.Load(typed.Concat(disabled));
            PathParameters.Load(RequestUrl.SynchronizePathParameters(address, PathParameters.ToModels()));
        }
        finally { _synchronizing = false; }
        Edited();
    }

    private void QueryChanged()
    {
        if (_synchronizing) return;
        _synchronizing = true;
        try { UrlText = RequestUrl.Compose(_address, Query.ToModels()); }
        finally { _synchronizing = false; }
        Edited();
    }

    [RelayCommand] private void ShowSection(string? section) { if (!string.IsNullOrEmpty(section)) Section = section; }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSend))]
    private Task SendAsync(CancellationToken cancellationToken) => _owner.SendAsync(this, cancellationToken);

    [RelayCommand] private Task SaveAsync() => _owner.SaveTabAsync(this, saveAs: false);
    [RelayCommand] private Task SaveAsAsync() => _owner.SaveTabAsync(this, saveAs: true);
    [RelayCommand] private void CopyCurl() => _owner.CopyCurl(this);
    [RelayCommand] private void CopyAs() { if (HasGrpcBody) _owner.CopyGrpcurl(this, CopyWithCredentials); else _owner.CopyAs(this, CopyTarget, CopyWithCredentials); }

    // ------------------------------------------------------------------ from the response's JSON tree

    [RelayCommand]
    private void CopyJsonPath(JsonTreeNode? node)
    {
        if (node is { IsMore: false }) _owner.CopyText(node.Path, "Copied the path " + node.Path);
    }

    [RelayCommand]
    private void CopyJsonValue(JsonTreeNode? node)
    {
        if (node is not { IsMore: false } || Response?.Response is not { } response) return;
        _owner.CopyText(JsonTree.ValueAt(response.Text, node.Path) ?? "", "Copied the value at " + node.Path);
    }

    /// <summary>Adds a test that the value at this point of the response stays what it is now.</summary>
    [RelayCommand]
    private void AddTestForJson(JsonTreeNode? node)
    {
        if (node is not { IsMore: false }) return;
        var test = node.IsContainer
            ? new ResponseTest { Subject = TestSubject.JsonValue, Target = node.Path, Operator = TestOperator.HasType, Expected = node.Type }
            : node.Value is { } value
                ? new ResponseTest { Subject = TestSubject.JsonValue, Target = node.Path, Operator = TestOperator.Equals, Expected = value }
                : new ResponseTest { Subject = TestSubject.JsonValue, Target = node.Path, Operator = TestOperator.Exists };
        Checks.Add(test);
        Section = TestsSection;
        _owner.Report($"Added the test: {ResponseTestRules.Describe(test)}. Send again to run it.");
    }

    /// <summary>Stores the value at this point of the response in a variable each time the request is sent.</summary>
    [RelayCommand]
    private async Task CaptureJsonAsync(JsonTreeNode? node)
    {
        if (node is not { IsMore: false }) return;
        var suggested = node.Name.TrimStart('[').TrimEnd(']').Trim();
        if (suggested.Length == 0 || suggested == "$" || char.IsDigit(suggested[0])) suggested = "value";
        var name = await _owner.PromptAsync("Capture into a variable", $"Each time this request is sent, the value at {node.Path} is stored in the variable:", suggested);
        if (string.IsNullOrWhiteSpace(name)) return;
        Checks.Add(new ResponseCapture { Variable = name.Trim(), Source = CaptureSource.JsonValue, Expression = node.Path, Secret = WpfStudio.Api.Import.PostmanScripts.LooksSecret(name) });
        Section = TestsSection;
        _owner.Report($"Added a capture into {{{{{name.Trim()}}}}}. It is stored when the request is next sent.");
    }
    [RelayCommand] private void GenerateModels() => _owner.OpenCodeGenerator(this);

    [RelayCommand]
    private async Task BrowseBodyFileAsync()
    {
        if (await _owner.PickFileAsync("Choose the file to send") is { } path) BodyFilePath = path;
    }

    /// <summary>Indents a JSON body, so a pasted one-liner can be read and edited.</summary>
    [RelayCommand]
    private void FormatBody()
    {
        if (BodyMode == BodyMode.GraphQL) { FormatGraphQLVariables(); return; }
        if (BodyMode is not (BodyMode.Json or BodyMode.Grpc) || Body.Trim().Length == 0) return;
        try
        {
            using var document = JsonDocument.Parse(Body, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            Body = JsonSerializer.Serialize(document.RootElement, ApiJson.Readable);
        }
        catch (JsonException exception) { _owner.Report("The body is not valid JSON: " + exception.Message); }
    }

    private void FormatGraphQLVariables()
    {
        if (GraphQLVariables.Trim().Length == 0) return;
        try
        {
            using var document = JsonDocument.Parse(GraphQLVariables, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            GraphQLVariables = JsonSerializer.Serialize(document.RootElement, ApiJson.Readable);
        }
        catch (JsonException exception) { _owner.Report("The variables are not valid JSON: " + exception.Message); }
    }
}
