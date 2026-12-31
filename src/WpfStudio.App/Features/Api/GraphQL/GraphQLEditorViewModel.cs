using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.GraphQL;
using WpfStudio.Api.Requests;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The GraphQL body of one request: its schema (fetched, cached or loaded from a file), the problems in the query,
/// the operation to send, completion, Prettify, and the schema explorer. The query is checked a moment after typing
/// stops, off the UI thread, against a schema that was indexed once when it arrived. What is typed elsewhere in the
/// request arrives as a message on the request's own messenger.
/// </summary>
public sealed partial class GraphQLEditorViewModel :
    ObservableRecipient,
    IRecipient<BodyTextChangedMessage>,
    IRecipient<GraphQLOperationChangedMessage>,
    IRecipient<AddressEditedMessage>,
    IRecipient<AddressResolvedMessage>
{
    /// <summary>How long typing must pause before the query is checked again.</summary>
    internal static TimeSpan AnalysisDelay { get; set; } = TimeSpan.FromMilliseconds(300);
    private const string NoSchema = "No schema yet: Fetch schema asks the server for it, so fields complete and the query is checked.";
    private readonly ApiRequestTabViewModel _tab;
    private readonly RequestBodyViewModel _body;
    private readonly ApiClientViewModel _owner;
    private CancellationTokenSource? _analysis;
    private CancellationTokenSource? _lookup;
    private int _version;
    private bool _isShown;
    private string? _lookedUpEndpoint;

    internal GraphQLEditorViewModel(IMessenger messenger, ApiRequestTabViewModel tab, ApiClientViewModel owner)
        : base(messenger)
    {
        _tab = tab;
        _body = tab.Body;
        _owner = owner;
        IsActive = true;
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSchema))] public partial GraphQLSchemaEntry? SchemaEntry { get; private set; }
    [ObservableProperty] public partial string SchemaStatus { get; private set; } = NoSchema;
    /// <summary>The problems in the query, for the squiggles; syntax only until there is a schema.</summary>
    [ObservableProperty] public partial IReadOnlyList<GraphQLDiagnostic> Diagnostics { get; private set; } = [];
    /// <summary>"2 problems · line 3: …", or empty when there are none.</summary>
    [ObservableProperty] public partial string ProblemSummary { get; private set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOperationChoice))] public partial IReadOnlyList<string> Operations { get; private set; } = [];
    /// <summary>Said when the operation to send is a subscription, which needs a connection this client does not open.</summary>
    [ObservableProperty] public partial string SubscriptionNote { get; private set; } = "";
    [ObservableProperty] public partial GraphQLExplorerViewModel? Explorer { get; private set; }

    public GraphQLSchema? Schema => SchemaEntry?.Schema;
    public bool HasSchema => SchemaEntry is not null;
    public bool HasOperationChoice => Operations.Count > 1;
    /// <summary>The query as last checked, for the explorer's ticks.</summary>
    public GraphQLDocument? Document { get; private set; }

    /// <summary>The operation sent, chosen in the dropdown when the document has several.</summary>
    public string? SelectedOperation
    {
        get => _body.GraphQLOperation;
        set => _body.GraphQLOperation = value;
    }

    /// <summary>Called when the body editor is shown: finds the schema for the address and checks the query.</summary>
    public void Activate()
    {
        // The endpoint can change without the address changing: {{baseUrl}} resolves to another server in another environment.
        if (!_isShown)
        {
            _owner.PropertyChanged += OwnerChanged;
        }

        _isShown = true;
        LookUpSchema(TimeSpan.Zero);
        ScheduleAnalysis(TimeSpan.Zero);
    }

    /// <summary>Called when the body editor is hidden: typing elsewhere in the request no longer starts checks.</summary>
    public void Deactivate()
    {
        if (_isShown)
        {
            _owner.PropertyChanged -= OwnerChanged;
        }

        _isShown = false;
        _analysis?.Cancel();
        _lookup?.Cancel();
    }

    /// <summary>
    /// The query was typed into, so it is checked once typing pauses.
    /// </summary>
    public void Receive(BodyTextChangedMessage message)
    {
        if (_isShown)
        {
            ScheduleAnalysis(AnalysisDelay);
        }
    }

    /// <summary>
    /// Another operation is the one to send, so its note and the explorer's ticks follow.
    /// </summary>
    public void Receive(GraphQLOperationChangedMessage message)
    {
        OnPropertyChanged(nameof(SelectedOperation));
        DescribeOperation();
        if (Document is not null)
        {
            Explorer?.RefreshTicks(Document, SelectedOperation);
        }
    }

    /// <summary>
    /// The address was edited, so it may belong to another schema.
    /// </summary>
    public void Receive(AddressEditedMessage message) => LookUpSchemaWhileShown();

    /// <summary>
    /// A variable in the address has another value, so it may belong to another schema.
    /// </summary>
    public void Receive(AddressResolvedMessage message) => LookUpSchemaWhileShown();

    private void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApiClientViewModel.ActiveEnvironment))
        {
            LookUpSchemaWhileShown();
        }
    }

    private void LookUpSchemaWhileShown()
    {
        if (_isShown)
        {
            LookUpSchema(AnalysisDelay);
        }
    }

    // ------------------------------------------------------------------ checking the query

    private void ScheduleAnalysis(TimeSpan delay)
    {
        _analysis?.Cancel();
        _analysis?.Dispose();
        var pending = _analysis = new CancellationTokenSource();
        AnalyzeLaterAsync(delay, pending.Token).Forget(fault => _owner.Report("The query could not be checked: " + fault.Message));
    }

    private async Task AnalyzeLaterAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);
            await AnalyzeNowAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Parses and checks the query now; a check started later wins over this one.</summary>
    internal async Task AnalyzeNowAsync(CancellationToken cancellationToken = default)
    {
        var version = ++_version;
        var text = _body.Text;
        var schema = Schema;
        var (document, diagnostics) = await Task.Run(() =>
        {
            var parsed = GraphQLDocument.Parse(text);
            return (parsed, GraphQLValidator.Validate(parsed, schema));
        }, cancellationToken);
        if (version != _version) return;
        Show(document, diagnostics);
    }

    private void Show(GraphQLDocument document, IReadOnlyList<GraphQLDiagnostic> diagnostics)
    {
        Document = document;
        Diagnostics = diagnostics;
        var errors = diagnostics.Count(diagnostic => diagnostic.Severity == GraphQLSeverity.Error);
        if (diagnostics.Count == 0) ProblemSummary = "";
        else
        {
            var first = diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == GraphQLSeverity.Error) ?? diagnostics[0];
            var line = 1 + document.Text.AsSpan(0, Math.Min(first.Start, document.Text.Length)).Count('\n');
            var count = errors > 0 ? (errors == 1 ? "1 problem" : errors + " problems") : (diagnostics.Count == 1 ? "1 warning" : diagnostics.Count + " warnings");
            ProblemSummary = $"{count} · line {line}: {first.Message}";
        }
        var operations = document.Operations.ToList();
        var names = operations.Where(operation => operation.Name is { IsMissing: false }).Select(operation => operation.Name!.Value).Distinct(StringComparer.Ordinal).ToList();
        if (!names.SequenceEqual(Operations)) Operations = names;
        // Several operations need one chosen; with one, a name that is no longer in the document is dropped.
        if (operations.Count > 1 && (SelectedOperation is null || !names.Contains(SelectedOperation))) SelectedOperation = names.FirstOrDefault();
        else if (operations.Count <= 1 && SelectedOperation is not null && !names.Contains(SelectedOperation)) SelectedOperation = null;
        DescribeOperation();
        Explorer?.RefreshTicks(document, SelectedOperation);
    }

    private void DescribeOperation() =>
        SubscriptionNote = Document?.OperationNamed(SelectedOperation) is { Kind: GraphQLOperationKind.Subscription }
            ? "Subscriptions are not sent from here: they need a WebSocket or event stream connection. Send posts the document once, and most servers refuse a subscription that way."
            : "";

    /// <summary>The completion list at a caret: the query is small and parsed again, the schema is only looked up.</summary>
    public GraphQLCompletionResult Complete(string text, int caret) => GraphQLCompletion.Complete(Schema, text, caret);

    // ------------------------------------------------------------------ the schema

    private void LookUpSchema(TimeSpan delay)
    {
        _lookup?.Cancel();
        _lookup?.Dispose();
        var pending = _lookup = new CancellationTokenSource();
        LookUpSchemaAsync(delay, pending.Token).Forget(fault => _owner.Report("The saved schema could not be read: " + fault.Message));
    }

    // The address is typed a character at a time: it is resolved once typing pauses, and a cached schema read only for a new endpoint.
    private async Task LookUpSchemaAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay > TimeSpan.Zero)
        {
            try { await Task.Delay(delay, cancellationToken); }
            catch (OperationCanceledException) { return; }
        }
        var endpoint = _owner.GraphQLEndpointOf(_tab);
        if (endpoint == _lookedUpEndpoint) return;
        _lookedUpEndpoint = endpoint;
        if (endpoint is null)
        {
            // The address no longer resolves (a variable the new environment lacks): the old endpoint's schema no longer applies.
            if (SchemaEntry is { Endpoint.Length: > 0 }) Forget();
            return;
        }
        GraphQLSchemaEntry? entry;
        try { entry = await _owner.CachedGraphQLSchemaAsync(endpoint, cancellationToken); }
        catch (OperationCanceledException) { return; }
        if (cancellationToken.IsCancellationRequested) return;
        if (entry is not null) Use(entry);
        // The address now points elsewhere: the old schema would complete and check the wrong fields.
        else if (SchemaEntry is { Endpoint.Length: > 0 } other && other.Endpoint != endpoint) Forget();
    }

    private void Forget()
    {
        SchemaEntry = null;
        Explorer = null;
        SchemaStatus = NoSchema;
        ScheduleAnalysis(TimeSpan.Zero);
    }

    private void Use(GraphQLSchemaEntry entry)
    {
        SchemaEntry = entry;
        _lookedUpEndpoint = entry.Endpoint.Length > 0 ? entry.Endpoint : _lookedUpEndpoint;
        SchemaStatus = Describe(entry);
        Explorer = new GraphQLExplorerViewModel(this, entry.Schema);
        ScheduleAnalysis(TimeSpan.Zero);
    }

    private static string Describe(GraphQLSchemaEntry entry) =>
        $"{entry.Schema.TypeCount:N0} types, {(entry.Source == "introspection" ? "fetched" : "loaded from " + entry.Source)} {entry.FetchedAt.ToLocalTime():g}";

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task FetchSchemaAsync(CancellationToken cancellationToken)
    {
        SchemaStatus = "Fetching the schema…";
        try
        {
            var entry = await _owner.FetchGraphQLSchemaAsync(_tab, cancellationToken);
            Use(entry);
            _owner.Report($"Fetched the schema of {entry.Endpoint}: {entry.Schema.TypeCount:N0} types.");
        }
        catch (Exception exception) when (exception is ApiRequestException or GraphQLSchemaException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            SchemaStatus = exception.Message;
            _owner.Report("The schema was not fetched: " + exception.Message);
        }
        catch (OperationCanceledException) { SchemaStatus = SchemaEntry is { } kept ? Describe(kept) : NoSchema; }
    }

    [RelayCommand]
    private async Task LoadSchemaFileAsync()
    {
        try
        {
            if (await _owner.LoadGraphQLSchemaFileAsync(_tab, CancellationToken.None) is { } entry) Use(entry);
        }
        catch (GraphQLSchemaException exception)
        {
            SchemaStatus = exception.Message;
            _owner.Report("The schema was not loaded: " + exception.Message);
        }
    }

    // ------------------------------------------------------------------ editing the query

    /// <summary>Lays the query out one selection per line. Comments are kept.</summary>
    [RelayCommand]
    private void Prettify()
    {
        _body.Text = GraphQLFormatter.Format(_body.Text);
    }

    /// <summary>
    /// A field was ticked or unticked in the explorer: the query is edited to match, and variables a required argument
    /// needs are added to the operation and to the variables' JSON.
    /// </summary>
    internal void ToggleField(GraphQLFieldPath path, bool include)
    {
        if (Schema is not { } schema) return;
        var result = include
            ? GraphQLQueryBuilder.Add(_body.Text, schema, SelectedOperation, path)
            : GraphQLQueryBuilder.Remove(_body.Text, SelectedOperation, path);
        if (result.Problem is { } problem) _owner.Report(problem);
        _body.Text = result.Text;
        if (result.AddedVariables.Count > 0)
        {
            _body.GraphQLVariables = GraphQLQueryBuilder.AddToVariables(_body.GraphQLVariables, result.AddedVariables, schema);
            _owner.Report("Added " + string.Join(", ", result.AddedVariables.Select(variable => "$" + variable.Name + ": " + variable.Type)) + ". Fill in the value under Variables.");
        }
        // The ticks follow the text at once rather than after the typing pause.
        ScheduleAnalysis(TimeSpan.Zero);
    }
}
