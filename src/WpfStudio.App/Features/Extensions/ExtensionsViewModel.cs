using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// The Extensions page: what the galleries offer, what is installed, and the review of a package before it is installed.
/// </summary>
public sealed partial class ExtensionsViewModel : ObservableRecipient, IRecipient<PackageReviewMessage>, IRecipient<ExtensionsChangedMessage>
{
    private readonly IExtensionInstaller _installer;
    private readonly IExtensionStore _store;
    private readonly IExtensionPictures _pictures;

    /// <summary>
    /// Creates the page.
    /// </summary>
    public ExtensionsViewModel(
        IExtensionInstaller installer,
        IExtensionStore store,
        IExtensionPictures pictures,
        GalleryViewModel gallery,
        InstalledExtensionsViewModel installed,
        GallerySourcesViewModel sources,
        CompanionsViewModel companions,
        ExtensionAdditions added,
        IMessenger messenger)
        : base(messenger)
    {
        _installer = installer;
        _store = store;
        _pictures = pictures;
        Gallery = gallery;
        Installed = installed;
        Sources = sources;
        Companions = companions;
        Added = added;
        IsActive = true;
    }

    /// <summary>
    /// What the galleries offer.
    /// </summary>
    public GalleryViewModel Gallery { get; }

    /// <summary>
    /// What is installed.
    /// </summary>
    public InstalledExtensionsViewModel Installed { get; }

    /// <summary>
    /// The galleries the user added.
    /// </summary>
    public GallerySourcesViewModel Sources { get; }

    /// <summary>
    /// The extensions that an installed one brings together or needs.
    /// </summary>
    public CompanionsViewModel Companions { get; }

    /// <summary>
    /// What the installed extensions add to the window.
    /// </summary>
    public ExtensionAdditions Added { get; }

    /// <summary>
    /// The package the user decides about, or null.
    /// </summary>
    [ObservableProperty]
    public partial InstallReviewViewModel? Review { get; private set; }

    /// <summary>
    /// What the last installation came to.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>
    /// Whether something takes effect only after WpfStudio starts again.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRestartNeeded { get; private set; }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (Review is not { } review)
        {
            return;
        }

        try
        {
            var result = await _installer.InstallAsync(review.Package);
            OnInstalled(result);
            ShowCompanions(result, review.Package.Contents.Companions);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Status = error.Message;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (Review is not { } review)
        {
            return;
        }

        _installer.Discard(review.Package);
        Review = null;
    }

    /// <inheritdoc/>
    public void Receive(PackageReviewMessage message)
    {
        Cancel();
        Status = "";
        Review = new InstallReviewViewModel(message.Review, _pictures);
    }

    /// <inheritdoc/>
    public void Receive(ExtensionsChangedMessage message) => IsRestartNeeded |= _store.Extensions.Any(extension => extension.IsLeaving);

    private void ShowCompanions(InstallResult result, IReadOnlyList<Companion> companions)
    {
        var isIncomplete = companions.Any(companion => !_store.Extensions.Any(extension => extension.Id.Equals(companion.Id, StringComparison.OrdinalIgnoreCase)));
        if (result.Extension is { } extension && isIncomplete)
        {
            Messenger.Send(new ShowCompanionsMessage(extension, companions));
        }
    }

    private void OnInstalled(InstallResult result)
    {
        Review = null;
        if (result.Extension is not { } extension)
        {
            Status = result.Problem;

            return;
        }

        IsRestartNeeded |= result.IsRestartNeeded;
        Status = result.IsRestartNeeded
            ? $"{extension.Name} {extension.Version} is installed. It replaces the older version when WpfStudio starts again."
            : $"{extension.Name} {extension.Version} is installed.";
        Messenger.Send(new ExtensionsChangedMessage());
        if (!result.IsRestartNeeded)
        {
            Messenger.Send(new ExtensionInstalledMessage(extension));
        }
    }
}
