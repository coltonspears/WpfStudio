using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Contracts;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Everything about the extension that is chosen in the gallery: facts, pages on the web, licence and screenshots.
/// </summary>
/// <param name="pictures">Reads the screenshots.</param>
/// <param name="desktop">Opens pages in the browser.</param>
/// <param name="download">Fetches the extension.</param>
public sealed partial class GalleryDetailsViewModel(IExtensionPictures pictures, IDesktopService desktop, GalleryDownloadViewModel download) : ObservableObject
{
    private const string NoLicense = "Its publisher gave no licence. Without one, they haven't said what you may do with it.";

    /// <summary>
    /// Fetches the extension.
    /// </summary>
    public GalleryDownloadViewModel Download { get; } = download;

    /// <summary>
    /// The extension, or null when none is chosen.
    /// </summary>
    [ObservableProperty]
    public partial GalleryRow? Row { get; private set; }

    /// <summary>
    /// What there is to know about it.
    /// </summary>
    public ObservableCollection<GalleryFact> Facts { get; } = [];

    /// <summary>
    /// Its pages on the web.
    /// </summary>
    public ObservableCollection<GalleryLink> Links { get; } = [];

    /// <summary>
    /// The pictures in its readme.
    /// </summary>
    public ObservableCollection<ImageSource> Screenshots { get; } = [];

    /// <summary>
    /// The picture that shows large.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScreenshots))]
    public partial ImageSource? Screenshot { get; set; }

    /// <summary>
    /// The text of its licence.
    /// </summary>
    [ObservableProperty]
    public partial string License { get; private set; } = "";

    /// <summary>
    /// Why something about it is missing. Empty when nothing is.
    /// </summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>
    /// Whether there are pictures of it.
    /// </summary>
    public bool HasScreenshots => Screenshot is not null;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync(GalleryRow row, CancellationToken cancellationToken)
    {
        try
        {
            var details = await row.Offer.Gallery.GetDetailsAsync(row.Extension, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Describe(details);
            License = details is { License.Length: > 0 } ? details.License : NoLicense;
            if (details?.Readme is { } readme)
            {
                await LoadScreenshotsAsync(readme, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Another extension was chosen in the meantime.
        }
        catch (Exception error)
        {
            Problem = error.Message;
        }
    }

    [RelayCommand]
    private void OpenLink(GalleryLink link) => desktop.OpenUrl(link.Address.AbsoluteUri);

    /// <summary>
    /// Shows another extension. What the list knows is there at once, and the rest follows.
    /// </summary>
    public void Show(GalleryRow? row)
    {
        if (row == Row)
        {
            return;
        }

        LoadCommand.Cancel();
        Download.Forget();
        Screenshots.Clear();
        Screenshot = null;
        License = "";
        Problem = "";
        Row = row;
        Describe(null);
        if (row is not null)
        {
            LoadCommand.Execute(row);
        }
    }

    private async Task LoadScreenshotsAsync(Uri readme, CancellationToken cancellationToken = default)
    {
        await foreach (var screenshot in pictures.ReadScreenshotsAsync(readme, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Screenshots.Add(screenshot);
            Screenshot ??= screenshot;
        }
    }

    private void Describe(GalleryDetails? details)
    {
        Facts.Clear();
        Links.Clear();
        if (Row is not { } row)
        {
            return;
        }

        AddFact("Version", row.Extension.Version);
        AddFact("Published", row.Extension.Published?.LocalDateTime.ToString("d MMM yyyy") ?? "");
        AddFact("Size", details?.PackageSize ?? "");
        AddFact("Made for", TargetsOf(details));
        AddFact("From", row.Offer.Gallery.Name);
        AddLink("Gallery page", "Globe", row.Extension.Page);
        AddLink("Source", "Braces", details?.Repository);
        AddLink("Issues", "Bug", details?.Issues);
        AddLink("Release notes", "Text", details?.ReleaseNotes);
    }

    // The same products for another kind of processor say nothing new.
    private static string TargetsOf(GalleryDetails? details) =>
        string.Join(", ", (details?.TargetNames ?? []).Select(name => name.Split(" (").First()).Distinct());

    private void AddFact(string label, string value)
    {
        if (value.Length > 0)
        {
            Facts.Add(new GalleryFact(label, value));
        }
    }

    private void AddLink(string title, string icon, Uri? address)
    {
        if (address is not null)
        {
            Links.Add(new GalleryLink(title, icon, address));
        }
    }
}
