using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// A table of rows that always ends with a blank one, as in Postman: typing into it adds the row and a new blank one
/// below. Every edit is sent as a <see cref="KeyValueTableEditedMessage"/>, so the request and the address bar stay in
/// step; loading rows is not an edit.
/// </summary>
public sealed partial class KeyValueTableViewModel : ObservableRecipient, IRecipient<KeyValueRowEditedMessage>
{
    /// <summary>
    /// Makes an empty table, which listens to its rows on <paramref name="messenger"/> from now on.
    /// </summary>
    public KeyValueTableViewModel(IMessenger messenger, KeyValueTableOptions options)
        : base(messenger)
    {
        Options = options;
        AddBlank();
        IsActive = true;
    }

    /// <summary>
    /// What the boxes ask for, and whether a row can be a secret or a file.
    /// </summary>
    public KeyValueTableOptions Options { get; }

    /// <summary>
    /// The rows, the last of which is always blank.
    /// </summary>
    public ObservableCollection<KeyValueRowViewModel> Rows { get; } = [];

    /// <summary>
    /// How many rows with a name are sent.
    /// </summary>
    public int Count => Rows.Count(row => row.IsEnabled && row.Key.Length > 0);

    /// <summary>
    /// The count beside a section's title, empty for none.
    /// </summary>
    public string CountLabel => Count == 0 ? "" : Count.ToString(CultureInfo.CurrentCulture);

    [RelayCommand]
    private void Remove(KeyValueRowViewModel? row)
    {
        if (row is null || (row == Rows.LastOrDefault() && row.IsBlank))
        {
            return;
        }

        Rows.Remove(row);
        KeepBlankLast();
        OnEdited();
    }

    [RelayCommand]
    private async Task BrowseFileAsync(KeyValueRowViewModel? row)
    {
        if (row is null || Options.PickFile is not { } pickFile || await pickFile() is not { } path)
        {
            return;
        }

        row.IsFile = true;
        row.Value = path;
        if (row.Key.Length == 0)
        {
            row.Key = Path.GetFileNameWithoutExtension(path);
        }
    }

    /// <summary>
    /// Shows these rows in place of the ones there are.
    /// </summary>
    public void Load(IEnumerable<KeyValue> rows)
    {
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new KeyValueRowViewModel(Messenger, row));
        }

        AddBlank();
        NotifyCount();
    }

    /// <summary>
    /// The rows as they are saved and sent, without the blank ones.
    /// </summary>
    public List<KeyValue> ToModels() => [.. Rows.Where(row => !row.IsBlank).Select(row => row.ToModel())];

    /// <summary>
    /// A row was typed into. The request's other tables send this too, and so can a row this table no longer has.
    /// </summary>
    public void Receive(KeyValueRowEditedMessage message)
    {
        if (!Rows.Contains(message.Row))
        {
            return;
        }

        KeepBlankLast();
        OnEdited();
    }

    private void KeepBlankLast()
    {
        if (Rows.LastOrDefault() is not { IsBlank: true })
        {
            AddBlank();
        }
    }

    private void AddBlank() => Rows.Add(new KeyValueRowViewModel(Messenger, new KeyValue()));

    private void OnEdited()
    {
        NotifyCount();
        Messenger.Send(new KeyValueTableEditedMessage(this));
    }

    private void NotifyCount()
    {
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CountLabel));
    }
}
