using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>One response of a mock route, as edited: status, content type, delay, headers and body.</summary>
public sealed partial class MockResponseViewModel : ObservableObject, IRecipient<KeyValueTableChangedMessage>, IDisposable
{
    private readonly MockResponse _model;
    private readonly IMessenger _messenger;

    internal MockResponseViewModel(MockResponse model, IMessenger? messenger = null)
    {
        _model = model;
        _messenger = messenger ?? new WeakReferenceMessenger();
        Headers = new KeyValueTableViewModel(
            "Header",
            "Value; {{name}} is filled in",
            messenger: _messenger,
            role: KeyValueTableRole.Generic);
        Name = model.Name;
        StatusCode = model.StatusCode;
        ContentType = model.ContentType;
        DelayMilliseconds = model.DelayMilliseconds;
        Body = model.Body;
        Headers.Load(model.Headers);
        _messenger.RegisterAll(this);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    [NotifyPropertyChangedFor(nameof(StatusChoices))]
    [NotifyPropertyChangedFor(nameof(BodyLanguage))]
    public partial int StatusCode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BodyLanguage))]
    public partial string ContentType { get; set; }

    [ObservableProperty]
    public partial int DelayMilliseconds { get; set; }

    [ObservableProperty]
    public partial string Body { get; set; }

    public KeyValueTableViewModel Headers { get; }

    /// <summary>"200 OK · Found" in the list of a route's responses.</summary>
    public string Label =>
        MockStatusCodes.Label(StatusCode)
        + (Name.Trim().Length > 0 && !MockStatusCodes.Reason(StatusCode).Equals(Name.Trim(), StringComparison.OrdinalIgnoreCase)
            ? " · " + Name.Trim()
            : "");

    /// <summary>The common statuses by name, and this response's own when it is not one of them.</summary>
    public IReadOnlyList<Choice<int>> StatusChoices =>
        MockStatusCodes.Common.Any(entry => entry.Code == StatusCode)
            ? MockServerViewModel.CommonStatuses
            : [.. MockServerViewModel.CommonStatuses, new(StatusCode, MockStatusCodes.Label(StatusCode))];

    public string BodyLanguage =>
        ContentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            ? "json"
            : ContentType.Contains("xml", StringComparison.OrdinalIgnoreCase) || ContentType.Contains("html", StringComparison.OrdinalIgnoreCase)
                ? "xml"
                : "text";

    public void Receive(KeyValueTableChangedMessage message)
    {
        if (ReferenceEquals(message.Source, Headers))
        {
            _messenger.Send(new MockResponseChangedMessage(this));
        }
    }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        Headers.Dispose();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Name) or nameof(StatusCode) or nameof(ContentType) or nameof(DelayMilliseconds) or nameof(Body))
        {
            _messenger.Send(new MockResponseChangedMessage(this));
        }
    }

    internal MockResponse ToModel()
    {
        var copy = ApiJson.Clone(_model);
        copy.Name = Name;
        copy.StatusCode = StatusCode;
        copy.ContentType = ContentType;
        copy.DelayMilliseconds = Math.Max(0, DelayMilliseconds);
        copy.Body = Body;
        copy.Headers = Headers.ToModels();
        return copy;
    }
}

/// <summary>One mock route, as a row of the routes grid and the editor below it.</summary>
public sealed partial class MockRouteViewModel : ObservableObject, IRecipient<KeyValueTableChangedMessage>, IRecipient<MockResponseChangedMessage>, IDisposable
{
    private readonly MockRoute _model;
    private readonly IMessenger _messenger;

    internal MockRouteViewModel(MockRoute model, IMessenger? messenger = null)
    {
        _model = model;
        _messenger = messenger ?? new WeakReferenceMessenger();
        Query = new KeyValueTableViewModel(
            "Query parameter",
            "Value; empty matches any",
            messenger: _messenger,
            role: KeyValueTableRole.Generic);
        Headers = new KeyValueTableViewModel(
            "Header",
            "Value; empty matches any",
            messenger: _messenger,
            role: KeyValueTableRole.Generic);
        Enabled = model.Enabled;
        Method = model.Method;
        Path = model.Path;
        Rule = model.Rule;
        Query.Load(model.Query);
        Headers.Load(model.Headers);
        foreach (var response in model.Responses.Count > 0 ? model.Responses : [MockRouteBuilder.EmptyResponse()])
        {
            Add(new MockResponseViewModel(response, _messenger));
        }
        SelectedResponse = Responses[0];
        _messenger.RegisterAll(this);
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial string Method { get; set; }

    [ObservableProperty]
    public partial string Path { get; set; }

    [ObservableProperty]
    public partial MockResponseRule Rule { get; set; }

    [ObservableProperty]
    public partial MockResponseViewModel? SelectedResponse { get; set; }

    public ObservableCollection<MockResponseViewModel> Responses { get; } = [];

    public KeyValueTableViewModel Query { get; }

    public KeyValueTableViewModel Headers { get; }

    /// <summary>Where the route came from: a collection or an OpenAPI description, or nothing for one added by hand.</summary>
    public string Source => _model.Source;

    /// <summary>The saved request or operation it was made from.</summary>
    public string Name => _model.Name;

    public string ResponsesLabel => Responses.Count == 1 ? "1 response" : Responses.Count.ToString(CultureInfo.CurrentCulture) + " responses";

    public string ConditionsLabel => Query.Count + Headers.Count == 0 ? "" : (Query.Count + Headers.Count).ToString(CultureInfo.CurrentCulture);

    public void Receive(KeyValueTableChangedMessage message)
    {
        if (!ReferenceEquals(message.Source, Query) && !ReferenceEquals(message.Source, Headers))
        {
            return;
        }
        OnPropertyChanged(nameof(ConditionsLabel));
        _messenger.Send(new MockRouteChangedMessage(this, Immediate: false));
    }

    public void Receive(MockResponseChangedMessage message)
    {
        if (Responses.Contains(message.Source))
        {
            _messenger.Send(new MockRouteChangedMessage(this, Immediate: false));
        }
    }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        Query.Dispose();
        Headers.Dispose();
        foreach (var response in Responses)
        {
            response.Dispose();
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Enabled) or nameof(Method) or nameof(Path) or nameof(Rule))
        {
            _messenger.Send(new MockRouteChangedMessage(this, Immediate: false));
        }
    }

    internal void Add(MockResponseViewModel response)
    {
        Responses.Add(response);
        OnPropertyChanged(nameof(ResponsesLabel));
    }

    internal void Remove(MockResponseViewModel response)
    {
        if (Responses.Count <= 1)
        {
            return;
        }
        var index = Responses.IndexOf(response);
        Responses.Remove(response);
        response.Dispose();
        if (ReferenceEquals(SelectedResponse, response) || SelectedResponse is null)
        {
            SelectedResponse = Responses[Math.Clamp(index, 0, Responses.Count - 1)];
        }
        OnPropertyChanged(nameof(ResponsesLabel));
        _messenger.Send(new MockRouteChangedMessage(this, Immediate: false));
    }

    internal MockRoute ToModel()
    {
        var copy = ApiJson.Clone(_model);
        copy.Enabled = Enabled;
        copy.Method = Method.Trim().ToUpperInvariant();
        copy.Path = Path.Trim();
        copy.Rule = Rule;
        copy.Query = Query.ToModels();
        copy.Headers = Headers.ToModels();
        copy.Responses = Responses.Select(response => response.ToModel()).ToList();
        return copy;
    }
}

/// <summary>A request the mock server answered, as the log lists it.</summary>
public sealed class MockLogEntryViewModel(MockLogEntry entry)
{
    public MockLogEntry Entry { get; } = entry;

    public string Time => Entry.Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);

    public string Method => Entry.Method.Length > 0 ? Entry.Method : "?";

    public string Target => Entry.Target;

    public string RouteText => Entry.Route ?? (Entry.Problem is { } problem ? problem : "No route");

    public string StatusText => MockStatusCodes.Label(Entry.StatusCode);

    public string DurationText => Entry.DurationMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms";

    public string Tone => Entry.StatusCode switch
    {
        >= 200 and < 300 => "Success",
        >= 300 and < 400 => "Redirect",
        >= 400 and < 500 => "ClientError",
        _ => "ServerError",
    };

    public IReadOnlyList<KeyValue> Headers => Entry.Headers;

    public string Body => Entry.BodyLength == 0
        ? ""
        : Entry.BodyLength > Entry.Body.Length
            ? Entry.Body + Environment.NewLine + Environment.NewLine + $"(The first {Entry.Body.Length:N0} characters of {Entry.BodyLength:N0} bytes.)"
            : Entry.Body;

    public string BodySummary => Entry.BodyLength == 0 ? "No body" : Entry.BodyLength.ToString("N0", CultureInfo.CurrentCulture) + " bytes";
}
