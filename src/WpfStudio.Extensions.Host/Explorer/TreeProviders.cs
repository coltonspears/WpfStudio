using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Editing.Parts;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Makes the parts of extensions that fill Solution Explorer, and follows the states in which they want to take part.
/// </summary>
internal sealed class TreeProviders : ObservableRecipient, ITreeProviders, IRecipient<PartsAddedMessage>
{
    private readonly ExtensionComposition _composition;
    private readonly ITroubles _troubles;
    private IReadOnlyList<TreeProvider> _all = [];
    private bool _isAsked;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="composition">Puts the parts together.</param>
    /// <param name="troubles">Is told which part fails.</param>
    /// <param name="messenger">Tells of extensions that are added, and is told when others take part.</param>
    public TreeProviders(ExtensionComposition composition, ITroubles troubles, IMessenger messenger)
        : base(messenger)
    {
        _composition = composition;
        _troubles = troubles;
        IsActive = true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<TreeProvider> Active => [.. _all.Where(provider => provider.IsActive)];

    /// <inheritdoc/>
    public IReadOnlyList<ISearchProvider> Searches { get; private set; } = [];

    /// <inheritdoc/>
    public void Receive(PartsAddedMessage message)
    {
        // Most extensions have nothing for the tree, and then no library is loaded for it.
        if (!_isAsked && (_composition.Exports(typeof(IAttachedCollectionSourceProvider)) || _composition.Exports(typeof(ISearchProvider))))
        {
            _isAsked = true;
            _ = OpenAsync();
        }
    }

    // Reading the libraries of extensions takes a moment, which must not be one in which the window stands still.
    private async Task OpenAsync()
    {
        try
        {
            await Task.Run(_composition.Prepare);
            var guests = _composition.GetService<TreeGuests>();
            _all = MakeProviders(guests);
            Searches = Make(guests.Searches);
            foreach (var context in _all.SelectMany(provider => provider.Contexts).Distinct())
            {
                context.UIContextChanged += OnContextChanged;
            }

            Messenger.Send(new TreeProvidersChangedMessage());
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(null, error);
        }
    }

    private void OnContextChanged(object? sender, UIContextChangedEventArgs args) => Messenger.Send(new TreeProvidersChangedMessage());

    private List<TreeProvider> MakeProviders(TreeGuests guests)
    {
        var made = new List<TreeProvider>();
        foreach (var guest in Orderer.Order(guests.Providers))
        {
            if (Make(guest) is { } part)
            {
                made.Add(new TreeProvider(part, PlaceOf(guest.Metadata), [.. guest.Metadata.Contexts.Select(UIContext.FromUIContextGuid)]));
            }
        }

        return made;
    }

    private List<T> Make<T>(IEnumerable<Lazy<T, PartInfo>> guests)
        where T : class => [.. Orderer.Order(guests).Select(Make).OfType<T>()];

    // One part that can't be made must not keep the others away.
    private T? Make<T>(Lazy<T, PartInfo> guest)
        where T : class
    {
        try
        {
            return guest.Value;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(guest.Metadata.Name, error);

            return null;
        }
    }

    private static EntryPlace PlaceOf(PartInfo info) =>
        info.Before.Contains(HierarchyItemsProviderNames.Contains, StringComparer.OrdinalIgnoreCase) ? EntryPlace.First : EntryPlace.Last;
}
