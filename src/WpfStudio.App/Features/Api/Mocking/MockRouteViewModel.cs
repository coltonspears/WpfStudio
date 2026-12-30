using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One mock route, as a row of the routes grid and the editor below it. What is typed is sent as a
/// <see cref="MockEditedMessage"/>, or by its tables as their own message, and what is switched or removed as a
/// <see cref="MockRoutesChangedMessage"/>, from when the route is made until it is removed.
/// </summary>
public sealed partial class MockRouteViewModel : ObservableRecipient, IRecipient<KeyValueTableEditedMessage>
{
    private readonly MockRoute _model;

    internal MockRouteViewModel(IMessenger messenger, MockRoute model)
        : base(messenger)
    {
        _model = model;
        IsEnabled = model.Enabled;
        Method = model.Method;
        Path = model.Path;
        Rule = model.Rule;
        Query = NewConditions("Query parameter", model.Query);
        Headers = NewConditions("Header", model.Headers);

        foreach (var response in model.Responses.DefaultIfEmpty(MockRouteBuilder.EmptyResponse()))
        {
            Add(response);
        }

        SelectedResponse = Responses.First();
        IsActive = true;
    }

    /// <summary>
    /// The responses the route can answer with. There is always at least one.
    /// </summary>
    public ObservableCollection<MockResponseViewModel> Responses { get; } = [];

    /// <summary>
    /// The query parameters a request needs for this route to match.
    /// </summary>
    public KeyValueTableViewModel Query { get; }

    /// <summary>
    /// The headers a request needs for this route to match.
    /// </summary>
    public KeyValueTableViewModel Headers { get; }

    /// <summary>
    /// The server answers with this route. One that is off is kept but never matches.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    /// <summary>
    /// The HTTP method the route answers, or a word that stands for any.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Method { get; set; }

    /// <summary>
    /// The path the route answers, such as /orders/{id}.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Path { get; set; }

    /// <summary>
    /// How one of several responses is chosen for a request.
    /// </summary>
    [ObservableProperty]
    public partial MockResponseRule Rule { get; set; }

    /// <summary>
    /// The response that the editor shows.
    /// </summary>
    [ObservableProperty]
    public partial MockResponseViewModel? SelectedResponse { get; set; }

    /// <summary>
    /// Where the route came from: a collection or an OpenAPI description, or nothing for one added by hand.
    /// </summary>
    public string Source => _model.Source;

    /// <summary>
    /// The saved request or operation it was made from.
    /// </summary>
    public string Name => _model.Name;

    /// <summary>
    /// How many responses there are, in words.
    /// </summary>
    public string ResponsesLabel => Responses.Count == 1
        ? "1 response"
        : Responses.Count.ToString(CultureInfo.CurrentCulture) + " responses";

    /// <summary>
    /// How many conditions a request has to meet, empty for none.
    /// </summary>
    public string ConditionsLabel => Query.Count + Headers.Count == 0
        ? ""
        : (Query.Count + Headers.Count).ToString(CultureInfo.CurrentCulture);

    /// <summary>
    /// Counts the conditions again when one is edited. The tables of every route and response send this.
    /// </summary>
    public void Receive(KeyValueTableEditedMessage message)
    {
        if (message.Table == Query || message.Table == Headers)
        {
            OnPropertyChanged(nameof(ConditionsLabel));
        }
    }

    internal MockResponseViewModel Add(MockResponse model)
    {
        var response = new MockResponseViewModel(Messenger, model);
        Responses.Add(response);
        OnPropertyChanged(nameof(ResponsesLabel));

        return response;
    }

    internal void Remove(MockResponseViewModel response)
    {
        if (Responses.Count <= 1)
        {
            return;
        }

        var index = Responses.IndexOf(response);
        response.IsActive = false;
        Responses.Remove(response);
        if (SelectedResponse is null || SelectedResponse == response)
        {
            SelectedResponse = Responses[Math.Clamp(index, 0, Responses.Count - 1)];
        }

        OnPropertyChanged(nameof(ResponsesLabel));
        SendSwitched();
    }

    internal MockRoute ToModel()
    {
        var copy = ApiJson.Clone(_model);
        copy.Enabled = IsEnabled;
        copy.Method = Method.Trim().ToUpperInvariant();
        copy.Path = Path.Trim();
        copy.Rule = Rule;
        copy.Query = Query.ToModels();
        copy.Headers = Headers.ToModels();
        copy.Responses = Responses.Select(response => response.ToModel()).ToList();

        return copy;
    }

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        if (IsActive)
        {
            Messenger.Send<MockEditedMessage>();
        }
    }

    partial void OnIsEnabledChanged(bool value) => SendSwitched();

    partial void OnRuleChanged(MockResponseRule value) => SendSwitched();

    private void SendSwitched()
    {
        if (IsActive)
        {
            Messenger.Send<MockRoutesChangedMessage>();
        }
    }

    private KeyValueTableViewModel NewConditions(string keyPlaceholder, List<KeyValue> rows)
    {
        var table = new KeyValueTableViewModel(Messenger, new KeyValueTableOptions
        {
            KeyPlaceholder = keyPlaceholder,
            ValuePlaceholder = "Value; empty matches any",
        });
        table.Load(rows);

        return table;
    }
}
