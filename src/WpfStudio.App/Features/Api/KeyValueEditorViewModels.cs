using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>An entry of a combo box: the value it stands for, what it is called, and a line about it.</summary>
public sealed record Choice<T>(T Value, string Label, string Description = "");

/// <summary>One editable row of a parameter, header, form, or variable table.</summary>
public sealed partial class KeyValueRowViewModel : ObservableObject
{
    private readonly IMessenger? _messenger;

    public KeyValueRowViewModel(IMessenger? messenger = null)
    {
        _messenger = messenger;
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueSuggestions))]
    public partial string Key { get; set; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    [ObservableProperty]
    public partial bool Secret { get; set; }

    [ObservableProperty]
    public partial bool IsFile { get; set; }

    public bool IsBlank => Key.Length == 0 && Value.Length == 0 && Description.Length == 0;

    /// <summary>For a header row: the usual values of the header named, offered as its value is typed.</summary>
    public IReadOnlyList<string> ValueSuggestions => HeaderCatalog.ValuesFor(Key);

    partial void OnEnabledChanged(bool value)
    {
        NotifyChanged();
    }

    partial void OnKeyChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnValueChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnDescriptionChanged(string value)
    {
        NotifyChanged();
    }

    partial void OnSecretChanged(bool value)
    {
        NotifyChanged();
    }

    partial void OnIsFileChanged(bool value)
    {
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        _messenger?.Send(new KeyValueRowChangedMessage(this));
    }

    public static KeyValueRowViewModel From(KeyValue model, IMessenger? messenger = null) => new(messenger)
    {
        Enabled = model.Enabled,
        Key = model.Key,
        Value = model.Value,
        Description = model.Description,
        Secret = model.Secret,
        IsFile = model.IsFile,
    };

    public KeyValue ToModel() => new()
    {
        Enabled = Enabled,
        Key = Key,
        Value = Value,
        Description = Description,
        Secret = Secret,
        IsFile = IsFile,
    };
}

/// <summary>
/// A table of rows that always ends with a blank one, as in Postman: typing into it adds the row and a new blank one
/// below. Changes are published through <see cref="IMessenger"/> according to <see cref="KeyValueTableRole"/>.
/// </summary>
public sealed partial class KeyValueTableViewModel : ObservableObject, IRecipient<KeyValueRowChangedMessage>, IDisposable
{
    private readonly Func<Task<string?>>? _pickFile;
    private readonly IMessenger _messenger;
    private readonly KeyValueTableRole _role;
    private readonly HashSet<KeyValueRowViewModel> _ownedRows = new(ReferenceEqualityComparer.Instance);
    private bool _loading;

    public KeyValueTableViewModel(
        string keyPlaceholder = "Key",
        string valuePlaceholder = "Value",
        bool allowFiles = false,
        bool allowSecrets = false,
        Func<Task<string?>>? pickFile = null,
        IMessenger? messenger = null,
        KeyValueTableRole role = KeyValueTableRole.Generic)
    {
        KeyPlaceholder = keyPlaceholder;
        ValuePlaceholder = valuePlaceholder;
        AllowFiles = allowFiles;
        AllowSecrets = allowSecrets;
        _pickFile = pickFile;
        _messenger = messenger ?? new WeakReferenceMessenger();
        _role = role;
        _messenger.RegisterAll(this);
        AddBlank();
    }

    public ObservableCollection<KeyValueRowViewModel> Rows { get; } = [];

    public string KeyPlaceholder { get; }

    public string ValuePlaceholder { get; }

    public bool AllowFiles { get; }

    public bool AllowSecrets { get; }

    /// <summary>Enabled rows with a name, for the count beside a tab's title.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountLabel))]
    public partial int Count { get; private set; }

    public string CountLabel => Count == 0
        ? ""
        : Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        _ownedRows.Clear();
    }

    public void Receive(KeyValueRowChangedMessage message)
    {
        if (_loading || !_ownedRows.Contains(message.Source))
        {
            return;
        }

        if (ReferenceEquals(message.Source, Rows.LastOrDefault()) && !message.Source.IsBlank)
        {
            AddBlank();
        }

        Notify();
    }

    public void Load(IEnumerable<KeyValue> rows)
    {
        _loading = true;
        try
        {
            _ownedRows.Clear();
            Rows.Clear();
            foreach (var row in rows)
            {
                Add(KeyValueRowViewModel.From(row, _messenger));
            }

            AddBlank();
        }
        finally
        {
            _loading = false;
        }

        SyncCount();
    }

    public List<KeyValue> ToModels() => Rows
        .Where(row => !row.IsBlank)
        .Select(row => row.ToModel())
        .ToList();

    [RelayCommand]
    private void Remove(KeyValueRowViewModel? row)
    {
        if (row is null || (ReferenceEquals(row, Rows.LastOrDefault()) && row.IsBlank))
        {
            return;
        }

        _ownedRows.Remove(row);
        Rows.Remove(row);
        if (Rows.Count == 0 || !Rows[^1].IsBlank)
        {
            AddBlank();
        }

        Notify();
    }

    [RelayCommand]
    private async Task BrowseFileAsync(KeyValueRowViewModel? row)
    {
        if (row is null || _pickFile is null)
        {
            return;
        }

        if (await _pickFile() is not { } path)
        {
            return;
        }

        row.IsFile = true;
        row.Value = path;
        if (row.Key.Length == 0)
        {
            row.Key = System.IO.Path.GetFileNameWithoutExtension(path);
        }
    }

    private void Add(KeyValueRowViewModel row)
    {
        _ownedRows.Add(row);
        Rows.Add(row);
    }

    private void AddBlank()
    {
        Add(new KeyValueRowViewModel(_messenger));
    }

    private void SyncCount()
    {
        Count = Rows.Count(row => row.Enabled && row.Key.Length > 0);
    }

    private void Notify()
    {
        SyncCount();
        switch (_role)
        {
            case KeyValueTableRole.Query:
                _messenger.Send(new QueryChangedMessage(this));
                break;
            case KeyValueTableRole.PathParameters:
                _messenger.Send(new PathParametersChangedMessage(this));
                break;
            case KeyValueTableRole.Headers:
                _messenger.Send(new HeadersChangedMessage(this));
                break;
            case KeyValueTableRole.Form:
                _messenger.Send(new FormChangedMessage(this));
                break;
            default:
                _messenger.Send(new KeyValueTableChangedMessage(this));
                break;
        }
    }
}
