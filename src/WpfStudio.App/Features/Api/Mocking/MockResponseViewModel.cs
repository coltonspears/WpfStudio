using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One response of a mock route, as edited: status, content type, delay, headers and body. What is typed is sent as a
/// <see cref="MockEditedMessage"/>, or by the table of headers as its own message, and a status chosen from the list as a
/// <see cref="MockRoutesChangedMessage"/>, from when the response is made until it is removed.
/// </summary>
public sealed partial class MockResponseViewModel : ObservableRecipient
{
    private static readonly IReadOnlyList<Choice<int>> CommonStatuses =
        MockStatusCodes.Common.Select(entry => new Choice<int>(entry.Code, MockStatusCodes.Label(entry.Code))).ToList();

    private readonly MockResponse _model;

    internal MockResponseViewModel(IMessenger messenger, MockResponse model)
        : base(messenger)
    {
        _model = model;
        Name = model.Name;
        StatusCode = model.StatusCode;
        ContentType = model.ContentType;
        DelayMilliseconds = model.DelayMilliseconds;
        Body = model.Body;
        Headers = new KeyValueTableViewModel(messenger, new KeyValueTableOptions
        {
            KeyPlaceholder = "Header",
            ValuePlaceholder = "Value; {{name}} is filled in",
        });
        Headers.Load(model.Headers);
        IsActive = true;
    }

    /// <summary>
    /// The headers sent with the response.
    /// </summary>
    public KeyValueTableViewModel Headers { get; }

    /// <summary>
    /// What the response is called in the list, and what an x-mock-response header can choose it by.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string Name { get; set; }

    /// <summary>
    /// The HTTP status the response is sent with.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    [NotifyPropertyChangedFor(nameof(StatusChoices))]
    public partial int StatusCode { get; set; }

    /// <summary>
    /// The Content-Type header, which also decides how the body is coloured.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(BodyLanguage))]
    public partial string ContentType { get; set; }

    /// <summary>
    /// How long the server waits before it answers.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial int DelayMilliseconds { get; set; }

    /// <summary>
    /// The text sent as the body, with variables still in their braces.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Body { get; set; }

    /// <summary>
    /// "200 OK · Found" in the list of a route's responses.
    /// </summary>
    public string Label
    {
        get
        {
            var status = MockStatusCodes.Label(StatusCode);
            var name = Name.Trim();
            var isNamed = name.Length > 0
                && !MockStatusCodes.Reason(StatusCode).Equals(name, StringComparison.OrdinalIgnoreCase);

            return isNamed ? status + " · " + name : status;
        }
    }

    /// <summary>
    /// The common statuses by name, and this response's own when it is not one of them.
    /// </summary>
    public IReadOnlyList<Choice<int>> StatusChoices => CommonStatuses.Any(choice => choice.Value == StatusCode)
        ? CommonStatuses
        : [.. CommonStatuses, new Choice<int>(StatusCode, MockStatusCodes.Label(StatusCode))];

    /// <summary>
    /// The language the body is coloured as.
    /// </summary>
    public string BodyLanguage
    {
        get
        {
            if (IsContentType("json"))
            {
                return "json";
            }

            return IsContentType("xml") || IsContentType("html") ? "xml" : "text";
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

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        if (IsActive)
        {
            Messenger.Send<MockEditedMessage>();
        }
    }

    partial void OnStatusCodeChanged(int value)
    {
        if (IsActive)
        {
            Messenger.Send<MockRoutesChangedMessage>();
        }
    }

    private bool IsContentType(string part) => ContentType.Contains(part, StringComparison.OrdinalIgnoreCase);
}
