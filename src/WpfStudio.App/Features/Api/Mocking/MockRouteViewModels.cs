using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>One response of a mock route, as edited: status, content type, delay, headers and body.</summary>
public sealed partial class MockResponseViewModel : ObservableObject
{
    private readonly MockResponse _model;

    internal MockResponseViewModel(MockResponse model)
    {
        _model = model;
        Name = model.Name; StatusCode = model.StatusCode; ContentType = model.ContentType; DelayMilliseconds = model.DelayMilliseconds; Body = model.Body;
        Headers.Load(model.Headers);
        Headers.Changed += () => Changed?.Invoke();
    }

    /// <summary>Raised for every edit, so the running server and the saved file follow.</summary>
    public event Action? Changed;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Label))] public partial string Name { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Label), nameof(StatusChoices), nameof(BodyLanguage))] public partial int StatusCode { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BodyLanguage))] public partial string ContentType { get; set; }
    [ObservableProperty] public partial int DelayMilliseconds { get; set; }
    [ObservableProperty] public partial string Body { get; set; }
    public KeyValueTableViewModel Headers { get; } = new("Header", "Value; {{name}} is filled in");

    /// <summary>"200 OK · Found" in the list of a route's responses.</summary>
    public string Label => MockStatusCodes.Label(StatusCode) + (Name.Trim().Length > 0 && !MockStatusCodes.Reason(StatusCode).Equals(Name.Trim(), StringComparison.OrdinalIgnoreCase) ? " · " + Name.Trim() : "");

    /// <summary>The common statuses by name, and this response's own when it is not one of them.</summary>
    public IReadOnlyList<Choice<int>> StatusChoices =>
        MockStatusCodes.Common.Any(entry => entry.Code == StatusCode) ? MockServerViewModel.CommonStatuses : [.. MockServerViewModel.CommonStatuses, new(StatusCode, MockStatusCodes.Label(StatusCode))];

    public string BodyLanguage => ContentType.Contains("json", StringComparison.OrdinalIgnoreCase) ? "json" : ContentType.Contains("xml", StringComparison.OrdinalIgnoreCase) || ContentType.Contains("html", StringComparison.OrdinalIgnoreCase) ? "xml" : "text";

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Name) or nameof(StatusCode) or nameof(ContentType) or nameof(DelayMilliseconds) or nameof(Body)) Changed?.Invoke();
    }

    internal MockResponse ToModel()
    {
        var copy = ApiJson.Clone(_model);
        copy.Name = Name; copy.StatusCode = StatusCode; copy.ContentType = ContentType; copy.DelayMilliseconds = Math.Max(0, DelayMilliseconds); copy.Body = Body;
        copy.Headers = Headers.ToModels();
        return copy;
    }
}

/// <summary>One mock route, as a row of the routes grid and the editor below it.</summary>
public sealed partial class MockRouteViewModel : ObservableObject
{
    private readonly MockRoute _model;

    internal MockRouteViewModel(MockRoute model)
    {
        _model = model;
        Enabled = model.Enabled; Method = model.Method; Path = model.Path; Rule = model.Rule;
        Query.Load(model.Query);
        Headers.Load(model.Headers);
        Query.Changed += ConditionsChanged;
        Headers.Changed += ConditionsChanged;
        foreach (var response in model.Responses.Count > 0 ? model.Responses : [MockRouteBuilder.EmptyResponse()]) Add(new MockResponseViewModel(response));
        SelectedResponse = Responses[0];
    }

    /// <summary>Raised for every edit, so the running server and the saved file follow.</summary>
    public event Action? Changed;

    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial string Method { get; set; }
    [ObservableProperty] public partial string Path { get; set; }
    [ObservableProperty] public partial MockResponseRule Rule { get; set; }
    [ObservableProperty] public partial MockResponseViewModel? SelectedResponse { get; set; }
    public ObservableCollection<MockResponseViewModel> Responses { get; } = [];
    public KeyValueTableViewModel Query { get; } = new("Query parameter", "Value; empty matches any");
    public KeyValueTableViewModel Headers { get; } = new("Header", "Value; empty matches any");

    /// <summary>Where the route came from: a collection or an OpenAPI description, or nothing for one added by hand.</summary>
    public string Source => _model.Source;
    /// <summary>The saved request or operation it was made from.</summary>
    public string Name => _model.Name;
    public string ResponsesLabel => Responses.Count == 1 ? "1 response" : Responses.Count.ToString(CultureInfo.CurrentCulture) + " responses";
    public string ConditionsLabel => Query.Count + Headers.Count == 0 ? "" : (Query.Count + Headers.Count).ToString(CultureInfo.CurrentCulture);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Enabled) or nameof(Method) or nameof(Path) or nameof(Rule)) Changed?.Invoke();
    }

    internal void Add(MockResponseViewModel response)
    {
        response.Changed += ResponseChanged;
        Responses.Add(response);
        OnPropertyChanged(nameof(ResponsesLabel));
    }

    internal void Remove(MockResponseViewModel response)
    {
        if (Responses.Count <= 1) return;
        var index = Responses.IndexOf(response);
        response.Changed -= ResponseChanged;
        Responses.Remove(response);
        if (ReferenceEquals(SelectedResponse, response) || SelectedResponse is null) SelectedResponse = Responses[Math.Clamp(index, 0, Responses.Count - 1)];
        OnPropertyChanged(nameof(ResponsesLabel));
        Changed?.Invoke();
    }

    private void ResponseChanged() => Changed?.Invoke();

    private void ConditionsChanged() { OnPropertyChanged(nameof(ConditionsLabel)); Changed?.Invoke(); }

    internal MockRoute ToModel()
    {
        var copy = ApiJson.Clone(_model);
        copy.Enabled = Enabled; copy.Method = Method.Trim().ToUpperInvariant(); copy.Path = Path.Trim(); copy.Rule = Rule;
        copy.Query = Query.ToModels(); copy.Headers = Headers.ToModels();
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
    public string Tone => Entry.StatusCode switch { >= 200 and < 300 => "Success", >= 300 and < 400 => "Redirect", >= 400 and < 500 => "ClientError", _ => "ServerError" };
    public IReadOnlyList<KeyValue> Headers => Entry.Headers;
    public string Body => Entry.BodyLength == 0 ? "" : Entry.BodyLength > Entry.Body.Length
        ? Entry.Body + Environment.NewLine + Environment.NewLine + $"(The first {Entry.Body.Length:N0} characters of {Entry.BodyLength:N0} bytes.)" : Entry.Body;
    public string BodySummary => Entry.BodyLength == 0 ? "No body" : Entry.BodyLength.ToString("N0", CultureInfo.CurrentCulture) + " bytes";
}
