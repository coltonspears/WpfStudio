using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// The galleries the user added, such as the one of a company.
/// </summary>
/// <param name="catalog">Keeps the galleries.</param>
/// <param name="messenger">Tells the list of extensions about a change.</param>
public sealed partial class GallerySourcesViewModel(IGalleryCatalog catalog, IMessenger messenger) : ObservableValidator
{
    /// <summary>
    /// The galleries.
    /// </summary>
    public ObservableCollection<GallerySource> Items { get; } = [];

    /// <summary>
    /// The name of a new one.
    /// </summary>
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [Required(ErrorMessage = "Give the gallery a name.")]
    public partial string Name { get; set; } = "";

    /// <summary>
    /// The address of a new one.
    /// </summary>
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [Required(ErrorMessage = "Enter the address of the gallery's feed.")]
    [Url(ErrorMessage = "Enter the address of the gallery's feed. It starts with https://.")]
    public partial string Address { get; set; } = "";

    /// <summary>
    /// Why the new one couldn't be added.
    /// </summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    private bool CanAdd => Name.Trim().Length > 0 && Address.Trim().Length > 0 && !HasErrors;

    [RelayCommand]
    private void Refresh()
    {
        Items.Clear();
        foreach (var source in catalog.Added)
        {
            Items.Add(source);
        }
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        try
        {
            Problem = await catalog.AddAsync(new GallerySource(Name.Trim(), Address.Trim()));
            if (Problem.Length == 0)
            {
                OnGalleriesChanged();
                Name = "";
                Address = "";
                ClearErrors();
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Problem = error.Message;
        }
    }

    [RelayCommand]
    private async Task RemoveAsync(GallerySource source)
    {
        try
        {
            await catalog.RemoveAsync(source);
            OnGalleriesChanged();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Problem = error.Message;
        }
    }

    private void OnGalleriesChanged()
    {
        Refresh();
        messenger.Send(new GalleriesChangedMessage());
    }
}
