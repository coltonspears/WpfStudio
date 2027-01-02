using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// The extensions that an installed one brings together or needs. Each is fetched, checked and accepted on its own, because
/// each has its own publisher and licence.
/// </summary>
public sealed partial class CompanionsViewModel : ObservableRecipient, IRecipient<ShowCompanionsMessage>, IRecipient<ExtensionsChangedMessage>
{
    private readonly IGalleryCatalog _catalog;
    private readonly IExtensionStore _store;
    private readonly IExtensionInstaller _installer;
    private IReadOnlyList<Companion> _companions = [];
    private IReadOnlyList<GalleryOffer> _offers = [];

    /// <summary>
    /// Creates the list, which stays hidden until an extension has such others.
    /// </summary>
    public CompanionsViewModel(IGalleryCatalog catalog, IExtensionStore store, IExtensionInstaller installer, IMessenger messenger)
        : base(messenger)
    {
        _catalog = catalog;
        _store = store;
        _installer = installer;
        IsActive = true;
    }

    /// <summary>
    /// The other extensions.
    /// </summary>
    public ObservableCollection<CompanionRow> Rows { get; } = [];

    /// <summary>
    /// Whether the list shows.
    /// </summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>
    /// What the list is about.
    /// </summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>
    /// What is happening, or what went wrong.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        Status = "Asking the galleries…";
        try
        {
            var listing = await _catalog.ListAsync(cancellationToken);
            _offers = listing.Offers;
            Status = string.Join(" ", listing.Problems);
            Fill();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = error.Message;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task DownloadAsync(CompanionRow? row, CancellationToken cancellationToken)
    {
        if (row?.Offer is not { } offer)
        {
            return;
        }

        Status = $"Fetching {row.Companion.Name}…";
        try
        {
            var review = await _installer.DownloadAsync(offer, cancellationToken: cancellationToken);
            Status = "";
            Messenger.Send(new PackageReviewMessage(review));
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled.";
        }
        catch (Exception error)
        {
            Status = error.Message;
        }
    }

    [RelayCommand]
    private void Close() => IsShown = false;

    /// <inheritdoc/>
    public void Receive(ShowCompanionsMessage message)
    {
        _companions = message.Companions;
        Title = message.Companions.Any(companion => companion.IsNeeded) ? $"{message.Extension.Name} needs other extensions" : $"{message.Extension.Name} brings these extensions together";
        Fill();
        IsShown = true;
        if (LoadCommand.CanExecute(null))
        {
            LoadCommand.Execute(null);
        }
    }

    /// <inheritdoc/>
    public void Receive(ExtensionsChangedMessage message) => Fill();

    private void Fill()
    {
        Rows.Clear();
        foreach (var companion in _companions)
        {
            Rows.Add(NewRow(companion));
        }
    }

    private CompanionRow NewRow(Companion companion)
    {
        var offer = _offers.FirstOrDefault(offer => offer.Extension.Id.Equals(companion.Id, StringComparison.OrdinalIgnoreCase));
        var installed = _store.Extensions.FirstOrDefault(current => current.Id.Equals(companion.Id, StringComparison.OrdinalIgnoreCase) && !current.IsLeaving);

        return new CompanionRow(companion, offer, installed?.Version ?? "");
    }
}
