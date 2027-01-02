using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Fetches a package from a gallery and hands it on for a look before anything is installed.
/// </summary>
/// <param name="installer">Fetches and checks the package.</param>
/// <param name="messenger">Tells the page that there is something to look at.</param>
public sealed partial class GalleryDownloadViewModel(IExtensionInstaller installer, IMessenger messenger) : ObservableObject
{
    /// <summary>
    /// How much of the package has arrived, from 0 to 100.
    /// </summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>
    /// What is being fetched, or why it didn't work. Empty when there is nothing to say.
    /// </summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [RelayCommand(CanExecute = nameof(CanDownload), IncludeCancelCommand = true)]
    private async Task DownloadAsync(GalleryRow row, CancellationToken cancellationToken)
    {
        Progress = 0;
        Status = $"Fetching {row.Extension.Name}…";
        try
        {
            var progress = new Progress<double>(share => Progress = share * 100);
            var review = await installer.DownloadAsync(row.Offer, progress, cancellationToken);
            Status = "";
            messenger.Send(new PackageReviewMessage(review));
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

    /// <summary>
    /// Takes back what the last download had to say, because another extension shows now.
    /// </summary>
    public void Forget()
    {
        if (!DownloadCommand.IsRunning)
        {
            Status = "";
        }
    }

    private static bool CanDownload(GalleryRow? row) => row is not null;
}
