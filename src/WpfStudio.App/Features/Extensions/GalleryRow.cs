using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// An extension in the list of what the galleries offer.
/// </summary>
/// <param name="offer">The extension and its gallery.</param>
/// <param name="pictures">Reads its icon.</param>
public sealed partial class GalleryRow(GalleryOffer offer, IExtensionPictures pictures) : ObservableObject
{
    /// <summary>
    /// The extension and its gallery.
    /// </summary>
    public GalleryOffer Offer { get; } = offer;

    /// <summary>
    /// The extension.
    /// </summary>
    public GalleryExtension Extension => Offer.Extension;

    /// <summary>
    /// The version on this computer. Empty when there is none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalled))]
    [NotifyPropertyChangedFor(nameof(State))]
    [NotifyPropertyChangedFor(nameof(ActionLabel))]
    public partial string InstalledVersion { get; set; } = "";

    /// <summary>
    /// Its icon, once it is there.
    /// </summary>
    [ObservableProperty]
    public partial ImageSource? Picture { get; private set; }

    /// <summary>
    /// Whether some version of it is on this computer.
    /// </summary>
    public bool IsInstalled => InstalledVersion.Length > 0;

    /// <summary>
    /// What the list says about it beside its name.
    /// </summary>
    public string State => HasUpdate ? "Update" : "Installed";

    /// <summary>
    /// What its button says.
    /// </summary>
    public string ActionLabel
    {
        get
        {
            if (!IsInstalled)
            {
                return "Install…";
            }

            return HasUpdate ? "Update…" : "Install again…";
        }
    }

    /// <summary>
    /// Its publisher and how old this version is, in one line.
    /// </summary>
    public string Origin => Extension.Published is { } published
        ? $"{Extension.Author} · {Age.Of(published, DateTimeOffset.Now)}"
        : Extension.Author;

    private bool HasUpdate => Version.TryParse(Extension.Version, out var offered)
        && Version.TryParse(InstalledVersion, out var installed)
        && offered > installed;

    // Runs when the row comes into view, so that only the icons somebody looks at are fetched.
    [RelayCommand]
    private async Task LoadPictureAsync() => Picture ??= await pictures.ReadIconAsync(Extension);

    /// <summary>
    /// Whether every word stands somewhere in what is known about it.
    /// </summary>
    public bool Matches(IEnumerable<string> words) => words.All(word =>
        Extension.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || Extension.Author.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || Extension.Description.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || Extension.Tags.Any(tag => tag.Contains(word, StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>
    /// Whether its publisher gave it this tag. Everything has the empty one.
    /// </summary>
    public bool IsAbout(string topic) => topic.Length == 0 || Extension.Tags.Contains(topic, StringComparer.OrdinalIgnoreCase);
}
