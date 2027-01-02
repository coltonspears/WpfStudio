using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// What the galleries offer, filtered by what the user types or chooses, with the details of one extension.
/// </summary>
public sealed partial class GalleryViewModel : ObservableRecipient, IRecipient<ExtensionsChangedMessage>, IRecipient<GalleriesChangedMessage>
{
    private readonly IGalleryCatalog _catalog;
    private readonly IExtensionStore _store;
    private readonly IExtensionPictures _pictures;
    private IReadOnlyList<GalleryRow> _all = [];
    private string _problems = "";
    private bool _isFilling;

    /// <summary>
    /// Creates the list. It is empty until the page is shown, so that starting WpfStudio contacts no gallery.
    /// </summary>
    public GalleryViewModel(
        IGalleryCatalog catalog,
        IExtensionStore store,
        IExtensionPictures pictures,
        GalleryDetailsViewModel details,
        IMessenger messenger)
        : base(messenger)
    {
        _catalog = catalog;
        _store = store;
        _pictures = pictures;
        Details = details;
        IsActive = true;
    }

    /// <summary>
    /// More about the selected extension.
    /// </summary>
    public GalleryDetailsViewModel Details { get; }

    /// <summary>
    /// What matches the search.
    /// </summary>
    public ObservableCollection<GalleryRow> Rows { get; } = [];

    /// <summary>
    /// What many extensions are about. The first one is empty and stands for everything.
    /// </summary>
    public ObservableCollection<string> Topics { get; } = [];

    /// <summary>
    /// What the user looks for.
    /// </summary>
    [ObservableProperty]
    public partial string Query { get; set; } = "";

    /// <summary>
    /// What the extensions in the list are about. Empty for everything.
    /// </summary>
    [ObservableProperty]
    public partial string? Topic { get; set; } = "";

    /// <summary>
    /// The order of the list.
    /// </summary>
    [ObservableProperty]
    public partial GalleryOrder Order { get; set; }

    /// <summary>
    /// The extension whose details show.
    /// </summary>
    [ObservableProperty]
    public partial GalleryRow? Selected { get; set; }

    /// <summary>
    /// What went wrong, or what the list holds.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_all.Count == 0)
        {
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        Status = "Asking the galleries…";
        try
        {
            var listing = await _catalog.ListAsync(cancellationToken);
            _all = [.. listing.Offers.Select(offer => new GalleryRow(offer, _pictures))];
            _problems = string.Join(" ", listing.Problems);
            MarkInstalled();
            FillTopics();
            Filter();
            ShowCount();
            Selected ??= Rows.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            // The galleries have changed in the meantime, and it began again.
        }
        catch (Exception error)
        {
            Status = error.Message;
        }
    }

    [RelayCommand]
    private void SearchFor(string text)
    {
        Topic = "";
        Query = text;
    }

    /// <inheritdoc/>
    public void Receive(ExtensionsChangedMessage message) => MarkInstalled();

    /// <inheritdoc/>
    public void Receive(GalleriesChangedMessage message)
    {
        // Before the page was shown there is nothing to bring up to date.
        if (_all.Count > 0)
        {
            RefreshCommand.Execute(null);
        }
    }

    partial void OnQueryChanged(string value) => FilterAndCount();

    partial void OnTopicChanged(string? value) => FilterAndCount();

    partial void OnOrderChanged(GalleryOrder value) => Filter();

    partial void OnSelectedChanged(GalleryRow? value)
    {
        // An emptied list loses its selection for a moment. The details would be fetched again for nothing.
        if (!_isFilling)
        {
            Details.Show(value);
        }
    }

    private void FilterAndCount()
    {
        if (!_isFilling)
        {
            Filter();
            ShowCount();
        }
    }

    private void Filter()
    {
        var chosen = Selected?.Extension.Id;
        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = _all
            .Where(row => row.IsAbout(Topic ?? "") && row.Matches(words))
            .InOrder(Order);

        _isFilling = true;
        Rows.Clear();
        foreach (var row in found)
        {
            Rows.Add(row);
        }

        Selected = Rows.FirstOrDefault(row => row.Extension.Id == chosen);
        _isFilling = false;
        Details.Show(Selected);
    }

    private void FillTopics()
    {
        var chosen = Topic ?? "";
        var topics = _all.Topics();

        _isFilling = true;
        Topics.Clear();
        foreach (var topic in topics.Prepend(""))
        {
            Topics.Add(topic);
        }

        Topic = Topics.Contains(chosen) ? chosen : "";
        _isFilling = false;
    }

    private void ShowCount()
    {
        if (_problems.Length > 0)
        {
            Status = _problems;
        }
        else if (_all.Count > 0)
        {
            Status = Rows.Count < _all.Count ? $"{Rows.Count} of {_all.Count} extensions" : $"{_all.Count} extensions";
        }
    }

    private void MarkInstalled()
    {
        foreach (var row in _all)
        {
            var installed = _store.Extensions.FirstOrDefault(current => current.Id.Equals(row.Extension.Id, StringComparison.OrdinalIgnoreCase) && !current.IsLeaving);
            row.InstalledVersion = installed?.Version ?? "";
        }
    }
}
