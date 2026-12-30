using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One editable row of a parameter, header, form or variable table. Every edit is sent as a
/// <see cref="KeyValueRowEditedMessage"/>, which its table receives.
/// </summary>
[NotifyPropertyChangedRecipients]
public sealed partial class KeyValueRowViewModel(IMessenger messenger, KeyValue model) : ObservableRecipient(messenger)
{
    /// <summary>
    /// The row is sent. One that is off is kept but left out.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = model.Enabled;

    /// <summary>
    /// The name of the parameter, header, field or variable.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueSuggestions))]
    public partial string Key { get; set; } = model.Key;

    /// <summary>
    /// The value sent, which can hold variables. For a file, its path.
    /// </summary>
    [ObservableProperty]
    public partial string Value { get; set; } = model.Value;

    /// <summary>
    /// A note about the row, which is not sent.
    /// </summary>
    [ObservableProperty]
    public partial string Description { get; set; } = model.Description;

    /// <summary>
    /// The value is hidden on screen, protected on disk and left out of exports.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSecret { get; set; } = model.Secret;

    /// <summary>
    /// The value is the path of a file to upload.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFile { get; set; } = model.IsFile;

    /// <summary>
    /// Nothing has been typed into the row yet.
    /// </summary>
    public bool IsBlank => Key.Length == 0 && Value.Length == 0 && Description.Length == 0;

    /// <summary>
    /// For a header row: the usual values of the header named, offered as its value is typed.
    /// </summary>
    public IReadOnlyList<string> ValueSuggestions => HeaderCatalog.ValuesFor(Key);

    /// <summary>
    /// The row as it is saved and sent.
    /// </summary>
    public KeyValue ToModel() => new()
    {
        Enabled = IsEnabled,
        Key = Key,
        Value = Value,
        Description = Description,
        Secret = IsSecret,
        IsFile = IsFile,
    };

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName) =>
        Messenger.Send(new KeyValueRowEditedMessage(this));
}
