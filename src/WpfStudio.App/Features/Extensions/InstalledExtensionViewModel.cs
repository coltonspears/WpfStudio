using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// An installed extension in the list.
/// </summary>
/// <param name="extension">The extension.</param>
/// <param name="store">Keeps the changes.</param>
/// <param name="installer">Judges it again after WpfStudio has changed.</param>
/// <param name="pictures">Reads its icon.</param>
/// <param name="messenger">Tells others about them.</param>
public sealed partial class InstalledExtensionViewModel(
    InstalledExtension extension,
    IExtensionStore store,
    IExtensionInstaller installer,
    IExtensionPictures pictures,
    IMessenger messenger) : ObservableObject
{
    private readonly bool _wasEnabled = extension.IsEnabled;
    private bool _isRead;

    /// <summary>
    /// The extension as it is kept.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note), nameof(ToggleLabel), nameof(RemoveLabel))]
    public partial InstalledExtension Extension { get; private set; } = extension;

    /// <summary>
    /// The other extensions that it brings together or needs.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompanions))]
    public partial IReadOnlyList<Companion> Companions { get; private set; } = [];

    /// <summary>
    /// Its icon, once it is read.
    /// </summary>
    [ObservableProperty]
    public partial ImageSource? Picture { get; private set; }

    /// <summary>
    /// Whether there are such others.
    /// </summary>
    public bool HasCompanions => Companions.Count > 0;

    /// <summary>
    /// Its publisher and version, in one line.
    /// </summary>
    public string Origin => $"{Extension.Publisher} · {Extension.Version}";

    /// <summary>
    /// What its first button says.
    /// </summary>
    public string ToggleLabel => Extension.IsEnabled ? "Turn off" : "Turn on";

    /// <summary>
    /// What its second button says.
    /// </summary>
    public string RemoveLabel => Extension.IsLeaving ? "Keep" : "Remove";

    /// <summary>
    /// What the user should know about it now.
    /// </summary>
    public string Note
    {
        get
        {
            if (Extension.IsLeaving)
            {
                return "Goes away when WpfStudio starts again.";
            }

            if (Extension.Trouble.Length > 0)
            {
                return Extension.Trouble;
            }

            if (Extension.IsEnabled != _wasEnabled)
            {
                return Extension.IsEnabled ? "Starts with WpfStudio next time." : "Runs until WpfStudio closes.";
            }

            return Extension.IsEnabled ? Extension.Compatibility : "Turned off.";
        }
    }

    [RelayCommand]
    private void ShowCompanions() => messenger.Send(new ShowCompanionsMessage(Extension, Companions));

    [RelayCommand]
    private Task ToggleAsync() => SaveAsync(Extension with { IsEnabled = !Extension.IsEnabled, Trouble = "" });

    [RelayCommand]
    private Task RemoveAsync() => SaveAsync(Extension with { IsLeaving = !Extension.IsLeaving });

    /// <summary>
    /// Reads what belongs to it, and judges it again when WpfStudio has changed since the last time.
    /// </summary>
    /// <param name="cancellationToken">Ends it early.</param>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_isRead)
        {
            return;
        }

        _isRead = true;
        if (await store.ReadIndexAsync(Extension, cancellationToken) is { } index)
        {
            Companions = index.Companions;
            Picture = await pictures.ReadIconAsync(store.PackageOf(Extension), index.Manifest.Icon, cancellationToken);
        }

        if (await installer.CheckAgainAsync(Extension, cancellationToken) is { } judged)
        {
            // The user may have turned it off in the meantime, so only the verdict is taken over.
            await KeepAsync(Extension with { Compatibility = judged.Compatibility, CheckedAgainst = judged.CheckedAgainst });
        }
    }

    private async Task SaveAsync(InstalledExtension changed)
    {
        await KeepAsync(changed);
        messenger.Send(new ExtensionsChangedMessage());
    }

    private async Task KeepAsync(InstalledExtension changed)
    {
        var before = Extension;
        Extension = changed;
        try
        {
            await store.UpdateAsync(changed);
        }
        catch
        {
            Extension = before;
            throw;
        }
    }
}
