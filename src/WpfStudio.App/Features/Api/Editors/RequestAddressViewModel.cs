using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The address bar of a request and its two parameter tables. The bar and the query's table are two views of the same
/// query: editing either updates the other, and is sent as an <see cref="AddressEditedMessage"/>.
/// </summary>
public sealed partial class RequestAddressViewModel : ObservableRecipient, IRecipient<KeyValueTableEditedMessage>
{
    private bool _isSynchronizing;

    /// <summary>
    /// Makes an empty address, which listens to its query's table on <paramref name="messenger"/> from now on.
    /// </summary>
    public RequestAddressViewModel(IMessenger messenger)
        : base(messenger)
    {
        Query = new KeyValueTableViewModel(messenger, new KeyValueTableOptions { KeyPlaceholder = "Parameter" });
        PathParameters = new KeyValueTableViewModel(messenger, new KeyValueTableOptions { KeyPlaceholder = "Name" });
        IsActive = true;
    }

    /// <summary>
    /// The parameters after the question mark. A row that is off is kept here only.
    /// </summary>
    public KeyValueTableViewModel Query { get; }

    /// <summary>
    /// The values of the <c>{name}</c> parts of the address.
    /// </summary>
    public KeyValueTableViewModel PathParameters { get; }

    /// <summary>
    /// The address without its query, which is what a saved request holds.
    /// </summary>
    public string Url { get; private set; } = "";

    /// <summary>
    /// The address bar: the address with its query, as typed.
    /// </summary>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>
    /// The address with its variables filled in and secrets masked; empty when it has no variables.
    /// </summary>
    [ObservableProperty]
    public partial string Preview { get; private set; } = "";

    /// <summary>
    /// "Not defined: version, tenant" when the address uses variables nothing defines.
    /// </summary>
    [ObservableProperty]
    public partial string MissingVariables { get; private set; } = "";

    /// <summary>
    /// A ws:// or wss:// address, as typed or with its variables filled in.
    /// </summary>
    public bool IsWebSocket =>
        WebSocketSession.IsWebSocketAddress(Text)
        || WebSocketSession.IsWebSocketAddress(Preview);

    /// <summary>
    /// Shows a request's saved address and parameters.
    /// </summary>
    public void Load(ApiRequest request)
    {
        Url = request.Url;
        Query.Load(request.Query);
        PathParameters.Load(request.PathParameters);
        ShowQuery();
    }

    /// <summary>
    /// Shows what the address resolves to, or nothing for null: an address without variables.
    /// </summary>
    public void ShowPreview(VariablePreviewResult? preview)
    {
        Preview = preview?.Text ?? "";
        MissingVariables = preview is { Missing.Count: > 0 } ? "Not defined: " + string.Join(", ", preview.Missing) : "";
    }

    /// <summary>
    /// A row of one of the request's tables was edited. The query's are written into the address.
    /// </summary>
    public void Receive(KeyValueTableEditedMessage message)
    {
        if (message.Table == Query)
        {
            ShowQuery();
        }
    }

    partial void OnTextChanged(string value)
    {
        if (!_isSynchronizing)
        {
            Read(value);
        }

        Messenger.Send<AddressEditedMessage>();
    }

    partial void OnPreviewChanged(string value) => Messenger.Send<AddressResolvedMessage>();

    private void Read(string text)
    {
        var typed = RequestAddress.Read(text, Query.ToModels(), PathParameters.ToModels());

        Url = typed.Address;
        Query.Load(typed.Query);
        PathParameters.Load(typed.PathParameters);
    }

    private void ShowQuery()
    {
        _isSynchronizing = true;
        try
        {
            Text = RequestUrl.Compose(Url, Query.ToModels());
        }
        finally
        {
            _isSynchronizing = false;
        }
    }
}
